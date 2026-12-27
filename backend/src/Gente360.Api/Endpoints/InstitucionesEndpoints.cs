using System.Text.Json;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

public static partial class InstitucionesEndpoints
{
    public const string PoliticaAdminPlataforma = "AdminPlataforma";
    public const string RolAdminPlataforma = "admin_plataforma";

    public sealed record AltaInstitucion(
        string Nombre, TipoInstitucion? Tipo, string PaqueteNormativo,
        string? TerminologiaJson, string? MarcaJson, string? ModulosJson, string? Codigo = null);

    public sealed record InstitucionDto(
        long Id, string? Codigo, string Nombre, TipoInstitucion? Tipo, string PaqueteNormativo,
        string TerminologiaJson, string MarcaJson, string ModulosJson);

    /// <summary>Activar exige dos correos de personas custodias; al desactivar se ignoran.</summary>
    public sealed record ActivacionPlanillas(bool Activo, string[]? Custodios);
    public sealed record ModuloPlanillas(bool Activo, string ModulosJson);

    public static void MapInstituciones(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/plataforma/instituciones").RequireAuthorization(PoliticaAdminPlataforma);

        g.MapPost("/", async (AltaInstitucion alta, IInstitucionRepositorio repo, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(alta.Nombre))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["nombre"] = ["El nombre es obligatorio."] });
            if (alta.Nombre.Trim().Length > 200)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["nombre"] = ["El nombre no puede exceder 200 caracteres."] });
            if (alta.Tipo is null || !Enum.IsDefined(alta.Tipo.Value))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["tipo"] = ["El tipo es obligatorio (Publico o Privado)."] });
            if (alta.PaqueteNormativo?.Trim().Length > 100)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["paqueteNormativo"] = ["El paquete normativo no puede exceder 100 caracteres."] });
            if (string.IsNullOrWhiteSpace(alta.PaqueteNormativo))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["paqueteNormativo"] = ["El paquete normativo es obligatorio."] });
            if (!JsonValido(alta.TerminologiaJson) || !JsonValido(alta.MarcaJson) || !JsonValido(alta.ModulosJson))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["json"] = ["Terminologia, marca y modulos deben ser JSON valido."] });
            // Ninguna institucion nace con planillas activo: no tendria custodias. Se activa con el PUT de abajo.
            if (ModulosInstitucion.Activo(alta.ModulosJson, ModulosInstitucion.Planillas))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["modulosJson"] = ["El m\u00f3dulo de planillas se activa aparte, designando a sus dos personas custodias."] });

            string codigo;
            if (string.IsNullOrWhiteSpace(alta.Codigo))
                codigo = await GenerarCodigoAsync(alta.Nombre, repo, ct);
            else
            {
                codigo = alta.Codigo.Trim().ToLowerInvariant();
                if (!FormatoCodigo().IsMatch(codigo))
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                        { ["codigo"] = ["El c\u00f3digo debe tener 2 a 40 caracteres: min\u00fasculas, d\u00edgitos y guiones."] });
            }

            Institucion creada;
            try
            {
                creada = await repo.CrearAsync(new Institucion
                {
                    Codigo = codigo,
                    Nombre = alta.Nombre.Trim(),
                    Tipo = alta.Tipo.Value,
                    PaqueteNormativo = alta.PaqueteNormativo.Trim(),
                    TerminologiaJson = alta.TerminologiaJson ?? "{}",
                    MarcaJson = alta.MarcaJson ?? "{}",
                    ModulosJson = alta.ModulosJson ?? "[]",
                }, ct);
            }
            catch (CodigoInstitucionDuplicadoException)
            {
                return Results.Conflict(new { error = "Ya existe una instituci\u00f3n con ese c\u00f3digo." });
            }
            return Results.Created($"/plataforma/instituciones/{creada.Id}", Mapear(creada));
        });

        g.MapGet("/", async (IInstitucionRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ct)).Select(Mapear)));

        g.MapPut("/{id:long}/modulos/planillas", ActivarPlanillasAsync);
    }

    /// <summary>
    /// Activa o desactiva planillas en una institucion. Activar exige dos correos distintos de usuarios activos de ESA
    /// institucion que pasen la aptitud de custodia (ICustodiaAccesos.ValidarCandidatoAsync); si alguno falla responde 422
    /// con ese correo y la regla, sin otros datos. Volver a activar con el modulo ya activo REDESIGNA: conserva la custodia
    /// vigente que sigue en la pareja, retira (retirado_en) la que sale y agrega la nueva; a quien entra se le suspenden sus
    /// accesos Confirmado a planilla (quien custodia nunca recibe el recurso). Desactivar solo quita la clave
    /// de la lista: custodias, accesos y datos se conservan. Nunca otorga permisos ni accesos reservados.
    /// </summary>
    private static async Task<IResult> ActivarPlanillasAsync(long id, ActivacionPlanillas cuerpo, Gente360DbContext db,
        ContextoInstitucionPeticion contexto, ICustodiaAccesos custodia, IBitacoraServicio bitacora, IContextoUsuario usuario,
        CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        // La sesion de plataforma no tiene institucion y la RLS le oculta los usuarios: se fija la institucion destino ANTES
        // de la primera consulta, solo para validar y designar custodias (y para que la bitacora quede en esa institucion).
        contexto.Establecer(id);
        if (!await db.Instituciones.AsNoTracking().AnyAsync(i => i.Id == id, ct)) return Results.NotFound();

        var pareja = new List<long>();
        if (cuerpo.Activo)
        {
            var correos = (cuerpo.Custodios ?? []).Select(c => (c ?? "").Trim().ToLowerInvariant()).ToList();
            if (correos.Count != 2 || correos.Any(c => c.Length == 0) || correos[0] == correos[1])
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["custodios"] = ["Se requieren exactamente dos correos distintos de personas custodias."] });
            foreach (var correo in correos)
            {
                var candidato = await db.Usuarios.AsNoTracking()
                    .Where(u => u.InstitucionId == id && u.Correo == correo && u.Activo)
                    .Select(u => new { u.Id, u.DebeCambiarClave }).FirstOrDefaultAsync(ct);
                // Clave temporal: quien administra la conoce y podria actuar como custodia; no se designa hasta cambiarla.
                var motivo = candidato is null
                    ? "El usuario no existe o no est\u00e1 activo en la instituci\u00f3n."
                    : candidato.DebeCambiarClave
                        ? "A\u00fan usa una clave temporal: debe ingresar y cambiarla antes de ser designada custodia."
                        : await custodia.ValidarCandidatoAsync(id, candidato.Id, ct);
                if (motivo is not null) return Results.UnprocessableEntity(new { correo, motivo });
                pareja.Add(candidato!.Id);
            }
        }

        // Validado todo, las escrituras van en una transaccion del contexto de la peticion (ninguna otra conexion en medio);
        // la fila de la institucion se bloquea para serializar con PUT /parametrizacion/modulos y con otra activacion.
        var ahora = DateTimeOffset.UtcNow;
        List<long> designados = [], retirados = [];
        List<(long UsuarioId, string Accion)> suspendidos = [];
        string anterior, nuevo;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            anterior = await ParametrizacionEndpoints.LeerModulosBloqueandoAsync(db, id, ct) ?? "[]";
            nuevo = ModulosInstitucion.Con(anterior, ModulosInstitucion.Planillas, cuerpo.Activo);
            if (cuerpo.Activo)
            {
                var vigentes = await db.CustodiosAcceso.AsNoTracking()
                    .Where(c => c.InstitucionId == id && c.Recurso == RecursosReservados.Planilla && c.RetiradoEn == null)
                    .Select(c => c.UsuarioId).ToListAsync(ct);
                retirados = vigentes.Where(v => !pareja.Contains(v)).Distinct().ToList();
                designados = pareja.Where(p => !vigentes.Contains(p)).ToList();
                if (retirados.Count > 0)
                    await db.CustodiosAcceso
                        .Where(c => c.InstitucionId == id && c.Recurso == RecursosReservados.Planilla && c.RetiradoEn == null
                            && retirados.Contains(c.UsuarioId))
                        .ExecuteUpdateAsync(s => s.SetProperty(c => c.RetiradoEn, ahora), ct);
                foreach (var u in designados)
                    db.CustodiosAcceso.Add(new CustodioAcceso
                    {
                        InstitucionId = id, UsuarioId = u, Recurso = RecursosReservados.Planilla,
                        DesignadoPor = actor, DesignadoEn = ahora,
                    });
                await db.SaveChangesAsync(ct);
                suspendidos = await SuspenderAccesosDeDesignadosAsync(db, id, designados, MotivoDesignacion, ct);
            }
            await db.Instituciones.Where(i => i.Id == id)
                .ExecuteUpdateAsync(b => b.SetProperty(i => i.ModulosJson, nuevo), ct);
            await tx.CommitAsync(ct);
        }

        // Bitacora despues del commit (otra conexion): solo ids de usuario, nunca correos ni datos salariales.
        var estabaActivo = ModulosInstitucion.Activo(anterior, ModulosInstitucion.Planillas);
        await bitacora.Registrar(cuerpo.Activo ? "modulo_activado" : "modulo_desactivado", "institucion",
            id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(new { modulo = ModulosInstitucion.Planillas, estabaActivo, custodios = pareja }), ct);
        foreach (var u in retirados)
            await bitacora.Registrar("acceso_reservado_custodia_retirada", "usuario", u.ToString(System.Globalization.CultureInfo.InvariantCulture),
                JsonSerializer.Serialize(new { recurso = RecursosReservados.Planilla, motivo = "redesignacion" }), ct);
        foreach (var u in designados)
            await bitacora.Registrar("acceso_reservado_custodia_designada", "usuario", u.ToString(System.Globalization.CultureInfo.InvariantCulture),
                JsonSerializer.Serialize(new { recurso = RecursosReservados.Planilla }), ct);
        foreach (var (u, accion) in suspendidos)
            await bitacora.Registrar("acceso_reservado_suspendido", "usuario", u.ToString(System.Globalization.CultureInfo.InvariantCulture),
                JsonSerializer.Serialize(new { recurso = RecursosReservados.Planilla, accion, motivo = MotivoDesignacion }), ct);

        return Results.Ok(new ModuloPlanillas(cuerpo.Activo, nuevo));
    }

    private const string MotivoDesignacion = "Designaci\u00f3n como custodia";

    /// <summary>
    /// Dentro de la transaccion de la activacion: pone en Suspendido los accesos Confirmado a planilla de quienes entran
    /// como custodia (quien custodia nunca recibe el recurso). No escribe bitacora: devuelve las filas para registrarlas
    /// despues del commit.
    /// </summary>
    private static async Task<List<(long UsuarioId, string Accion)>> SuspenderAccesosDeDesignadosAsync(Gente360DbContext db, long inst,
        List<long> designados, string motivo, CancellationToken ct)
    {
        if (designados.Count == 0) return [];
        var filas = await db.AccesosReservados
            .Where(a => a.InstitucionId == inst && designados.Contains(a.UsuarioId) && a.Recurso == RecursosReservados.Planilla
                && a.Estado == EstadoAccesoReservado.Confirmado)
            .ToListAsync(ct);
        if (filas.Count == 0) return [];
        foreach (var f in filas)
        {
            f.Estado = EstadoAccesoReservado.Suspendido;
            f.MotivoSuspension = motivo;
        }
        await db.SaveChangesAsync(ct);
        return [.. filas.Select(f => (f.UsuarioId, f.Accion))];
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z0-9-]{2,40}$")]
    private static partial System.Text.RegularExpressions.Regex FormatoCodigo();

    private static async Task<string> GenerarCodigoAsync(string nombre, IInstitucionRepositorio repo, CancellationToken ct)
    {
        var decomp = nombre.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (var ch in decomp)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var baseSlug = sb.ToString().Trim('-');
        if (baseSlug.Length > 34) baseSlug = baseSlug[..34].Trim('-');
        if (baseSlug.Length < 2) baseSlug = "institucion";
        var codigo = baseSlug;
        for (var n = 2; await repo.ExisteCodigoAsync(codigo, ct); n++) codigo = $"{baseSlug}-{n}";
        return codigo;
    }

    private static InstitucionDto Mapear(Institucion i) =>
        new(i.Id, i.Codigo, i.Nombre, i.Tipo, i.PaqueteNormativo, i.TerminologiaJson, i.MarcaJson, i.ModulosJson);

    private static bool JsonValido(string? json)
    {
        if (json is null) return true;
        try { System.Text.Json.JsonDocument.Parse(json).Dispose(); return true; }
        catch (System.Text.Json.JsonException) { return false; }
    }
}
