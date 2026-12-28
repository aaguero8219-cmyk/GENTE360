using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Manual de puestos específico por plaza (Inc 30 §6.7, §6.9): requisitos por tipo, marca de colegio profesional y marca
/// Finalizado. No se materializa fila alguna hasta el primer guardado (o hasta finalizar). El guardado diferencia por id
/// (con id actualiza, sin id inserta, los ausentes se borran) y asigna el orden desde la posición en el arreglo, contada por
/// tipo y base 0. Todo corre en UNA transacción con la fila de la plaza bloqueada, de modo que dos primeros guardados no crean
/// dos manuales; el índice único de (institución, plaza) es la última guarda. La bitácora se escribe tras el commit con ids.
/// Lectura = manual-puestos.ver; guardar, finalizar y reabrir = manual-puestos.gestionar.
/// </summary>
public static class ManualPuestosEspecificoEndpoints
{
    private const int TextoMax = 1000;
    private const int LineasPorTipoMax = 100;

    public sealed record LineaRequisito(long? Id, string? Tipo, long? GradoAcademicoId, string? Texto);
    public sealed record ManualEspecificoCuerpo(bool ColegioProfesional, IReadOnlyList<LineaRequisito>? Requisitos);
    public sealed record RequisitoVista(long Id, string Tipo, long? GradoAcademicoId, string? GradoAcademico, string Texto, int Orden);
    public sealed record ManualEspecificoVista(PuestoFila Puesto, bool ColegioProfesional, bool Finalizado, IReadOnlyList<RequisitoVista> Requisitos);

    public static void MapManualPuestosEspecifico(this IEndpointRouteBuilder app)
    {
        const string ruta = "/manual-puestos/puestos/{plazaId:long}/especifico";
        var lectura = app.MapGroup(ruta).RequireAuthorization().RequierePermiso(ManualPuestosParametrosEndpoints.Recurso, "ver");
        var escritura = app.MapGroup(ruta).RequireAuthorization().RequierePermiso(ManualPuestosParametrosEndpoints.Recurso, "gestionar");
        lectura.MapGet("", LeerAsync);
        escritura.MapPut("", GuardarAsync);
        escritura.MapPost("/finalizar", (long plazaId, ContextoInstitucionPeticion ctx, Gente360DbContext db, IContextoUsuario u,
            IBitacoraServicio b, TimeProvider r, CancellationToken ct) => CambiarMarcaAsync(plazaId, true, ctx, db, u, b, r, ct));
        escritura.MapPost("/reabrir", (long plazaId, ContextoInstitucionPeticion ctx, Gente360DbContext db, IContextoUsuario u,
            IBitacoraServicio b, TimeProvider r, CancellationToken ct) => CambiarMarcaAsync(plazaId, false, ctx, db, u, b, r, ct));
    }

    private static async Task<IResult> LeerAsync(long plazaId, ContextoInstitucionPeticion ctx, IEstructuraPuestos estructura,
        Gente360DbContext db, IReloj reloj, HttpContext http, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        if (await estructura.PuestoAsync(inst, plazaId, reloj.HoyCR(), ct) is not { } puesto) return Results.NotFound();
        if (!await ManualPuestosEstructuraEndpoints.VeMotivoAsync(http, ct)) puesto = ManualPuestosEstructuraEndpoints.Reservar(puesto);

        var manual = await db.ManualesPuestoEspecifico.AsNoTracking().SingleOrDefaultAsync(m => m.InstitucionId == inst && m.PlazaId == plazaId, ct);
        if (manual is null) return Results.Ok(new ManualEspecificoVista(puesto, false, false, []));

        var filas = await (from r in db.RequisitosPuestoEspecifico.AsNoTracking()
                           join g in db.CatalogoGradosAcademicos.AsNoTracking() on new { Id = r.GradoAcademicoId, r.InstitucionId } equals new { Id = (long?)g.Id, g.InstitucionId } into gs
                           from g in gs.DefaultIfEmpty()
                           where r.InstitucionId == inst && r.ManualPuestoEspecificoId == manual.Id
                           select new { r, Grado = g == null ? null : g.Nombre }).ToListAsync(ct);
        var requisitos = filas.OrderBy(f => f.r.Tipo).ThenBy(f => f.r.Orden).ThenBy(f => f.r.Id)
            .Select(f => new RequisitoVista(f.r.Id, f.r.Tipo.ToString(), f.r.GradoAcademicoId, f.Grado, f.r.Texto, f.r.Orden)).ToList();
        return Results.Ok(new ManualEspecificoVista(puesto, manual.ColegioProfesional, manual.Finalizado, requisitos));
    }

    private static async Task<IResult> GuardarAsync(long plazaId, ManualEspecificoCuerpo? cuerpo, ContextoInstitucionPeticion ctx,
        Gente360DbContext db, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        if (Validar(cuerpo, out var lineas) is { } invalido) return invalido;
        var requisitos = cuerpo!.Requisitos!;

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (!await BloquearPlazaAsync(db, inst, plazaId, ct)) return Results.NotFound();

            var manual = await db.ManualesPuestoEspecifico.SingleOrDefaultAsync(m => m.InstitucionId == inst && m.PlazaId == plazaId, ct);
            if (manual?.Finalizado == true) return Conflicto("El manual est\u00e1 finalizado: reabra para editarlo.");

            var existentes = manual is null ? [] : await db.RequisitosPuestoEspecifico
                .Where(r => r.InstitucionId == inst && r.ManualPuestoEspecificoId == manual.Id).ToDictionaryAsync(r => r.Id, ct);
            var errores = new Dictionary<string, string[]>();
            var gradosPedidos = lineas.Where(l => l.Tipo == TipoRequisitoEspecifico.Academico).Select(l => l.Grado!.Value).Distinct().ToList();
            var grados = await db.CatalogoGradosAcademicos.AsNoTracking()
                .Where(g => g.InstitucionId == inst && gradosPedidos.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Activo, ct);
            var posicion = new Dictionary<TipoRequisitoEspecifico, int>();
            for (var i = 0; i < lineas.Count; i++)
            {
                var l = lineas[i];
                var n = posicion.GetValueOrDefault(l.Tipo) + 1;
                posicion[l.Tipo] = n;
                var etiqueta = $"L\u00ednea {n} de {l.Tipo}";
                RequisitoPuestoEspecifico? fila = null;
                if (l.Id is { } id)
                {
                    if (!existentes.TryGetValue(id, out fila)) errores[$"requisitos[{i}].id"] = [$"{etiqueta}: la l\u00ednea no pertenece a este manual."];
                    else if (fila.Tipo != l.Tipo) errores[$"requisitos[{i}].tipo"] = [$"{etiqueta}: el tipo de una l\u00ednea existente no se puede cambiar."];
                }
                if (l.Tipo != TipoRequisitoEspecifico.Academico) continue;
                // El grado debe existir en la institucion; debe estar activo solo si la linea es nueva o cambia de grado: una linea
                // guardada que conserva su grado se acepta aunque el grado se haya desactivado despues.
                if (!grados.TryGetValue(l.Grado!.Value, out var activo))
                    errores[$"requisitos[{i}].gradoAcademicoId"] = [$"{etiqueta}: el grado acad\u00e9mico no existe."];
                else if (!activo && (fila is null || fila.GradoAcademicoId != l.Grado))
                    errores[$"requisitos[{i}].gradoAcademicoId"] = [$"{etiqueta}: el grado acad\u00e9mico est\u00e1 inactivo."];
            }
            if (errores.Count > 0) return Results.ValidationProblem(errores);

            var ahora = reloj.GetUtcNow();
            if (manual is null)
            {
                manual = new ManualPuestoEspecifico { InstitucionId = inst, PlazaId = plazaId };
                db.ManualesPuestoEspecifico.Add(manual);
            }
            manual.ColegioProfesional = cuerpo.ColegioProfesional;
            manual.FechaActualizacion = ahora;
            // El manual nuevo recibe su id al guardar; las lineas nuevas se ligan por navegacion de id, asi que se guarda antes.
            await db.SaveChangesAsync(ct);

            var conservados = new HashSet<long>();
            var contador = new Dictionary<TipoRequisitoEspecifico, int>();
            foreach (var l in lineas)
            {
                var orden = contador.GetValueOrDefault(l.Tipo);
                contador[l.Tipo] = orden + 1;
                if (l.Id is { } id)
                {
                    var fila = existentes[id];
                    fila.GradoAcademicoId = l.Grado;
                    fila.Texto = l.Texto;
                    fila.Orden = orden;
                    conservados.Add(id);
                }
                else
                {
                    db.RequisitosPuestoEspecifico.Add(new RequisitoPuestoEspecifico
                    {
                        InstitucionId = inst, ManualPuestoEspecificoId = manual.Id, Tipo = l.Tipo, GradoAcademicoId = l.Grado,
                        Texto = l.Texto, Orden = orden,
                    });
                }
            }
            db.RequisitosPuestoEspecifico.RemoveRange(existentes.Values.Where(r => !conservados.Contains(r.Id)));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation })
        {
            return Conflicto("El manual cambi\u00f3 mientras se guardaba; intente de nuevo.");
        }

        await bitacora.Registrar("manual_especifico_guardado", "plaza", plazaId.ToString(CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(new { plazaId }), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CambiarMarcaAsync(long plazaId, bool finalizar, ContextoInstitucionPeticion ctx, Gente360DbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (!await BloquearPlazaAsync(db, inst, plazaId, ct)) return Results.NotFound();
            var manual = await db.ManualesPuestoEspecifico.SingleOrDefaultAsync(m => m.InstitucionId == inst && m.PlazaId == plazaId, ct);
            if ((manual?.Finalizado ?? false) == finalizar)
                return Conflicto(finalizar ? "El manual ya est\u00e1 finalizado." : "El manual ya est\u00e1 en edici\u00f3n.");
            var ahora = reloj.GetUtcNow();
            if (manual is null)
            {
                manual = new ManualPuestoEspecifico { InstitucionId = inst, PlazaId = plazaId };
                db.ManualesPuestoEspecifico.Add(manual);
            }
            manual.Finalizado = finalizar;
            manual.FinalizadoPor = finalizar ? usuario.UsuarioId : null;
            manual.FechaFinalizado = finalizar ? ahora : null;
            manual.FechaActualizacion = ahora;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflicto("El manual cambi\u00f3 mientras se guardaba; intente de nuevo.");
        }

        await bitacora.Registrar(finalizar ? "manual_especifico_finalizado" : "manual_especifico_reabierto", "plaza",
            plazaId.ToString(CultureInfo.InvariantCulture), JsonSerializer.Serialize(new { plazaId }), ct);
        return Results.NoContent();
    }

    /// <summary>Bloquea la fila de la plaza (misma transacción) y confirma que es un puesto: con clase y no eliminada (§6.9).</summary>
    private static async Task<bool> BloquearPlazaAsync(Gente360DbContext db, long inst, long plazaId, CancellationToken ct) =>
        (await db.Database
            .SqlQuery<long>($"SELECT id AS \"Value\" FROM public.plaza WHERE id = {plazaId} AND institucion_id = {inst} AND clase_de_puesto_id IS NOT NULL AND estado <> 'Eliminada' FOR UPDATE")
            .ToListAsync(ct)).Count > 0;

    private sealed record LineaValida(long? Id, TipoRequisitoEspecifico Tipo, long? Grado, string Texto);

    /// <summary>Acumula todos los problemas de forma del cuerpo en un solo 400 (nada se escribe si hay alguno).</summary>
    private static IResult? Validar(ManualEspecificoCuerpo? cuerpo, out List<LineaValida> lineas)
    {
        lineas = [];
        var errores = new Dictionary<string, string[]>();
        if (cuerpo?.Requisitos is not { } requisitos) return CatalogosEndpoints.Invalido("requisitos", "La lista de requisitos es obligatoria.");
        for (var i = 0; i < requisitos.Count; i++)
        {
            var l = requisitos[i];
            if (l is null) { errores[$"requisitos[{i}]"] = ["La l\u00ednea es obligatoria."]; continue; }
            if (l.Tipo is null || !Enum.TryParse<TipoRequisitoEspecifico>(l.Tipo, true, out var tipo) || !Enum.IsDefined(tipo) || char.IsDigit(l.Tipo.Trim()[0]))
            {
                errores[$"requisitos[{i}].tipo"] = ["El tipo no es v\u00e1lido (Academico, Experiencia, Capacitacion, Legal u Otro)."];
                continue;
            }
            var texto = l.Texto?.Trim() ?? "";
            if (texto.Length > TextoMax || (texto.Length == 0 && tipo != TipoRequisitoEspecifico.Academico))
                errores[$"requisitos[{i}].texto"] = [$"El texto es obligatorio (1 a {TextoMax} caracteres)."];
            if (tipo == TipoRequisitoEspecifico.Academico && l.GradoAcademicoId is null)
                errores[$"requisitos[{i}].gradoAcademicoId"] = ["El grado acad\u00e9mico es obligatorio."];
            if (tipo != TipoRequisitoEspecifico.Academico && l.GradoAcademicoId is not null)
                errores[$"requisitos[{i}].gradoAcademicoId"] = ["Solo las l\u00edneas acad\u00e9micas llevan grado acad\u00e9mico."];
            lineas.Add(new LineaValida(l.Id, tipo, l.GradoAcademicoId, texto));
        }
        foreach (var grupo in lineas.GroupBy(l => l.Tipo).Where(g => g.Count() > LineasPorTipoMax))
            errores[$"requisitos.{grupo.Key}"] = [$"M\u00e1ximo {LineasPorTipoMax} l\u00edneas por tipo."];
        var repetidos = lineas.Where(l => l.Id is not null).GroupBy(l => l.Id).Any(g => g.Count() > 1);
        if (repetidos) errores["requisitos"] = ["Una l\u00ednea existente est\u00e1 repetida."];
        return errores.Count > 0 ? Results.ValidationProblem(errores) : null;
    }

    private static IResult Conflicto(string mensaje) => Results.Conflict(new { mensaje });
}
