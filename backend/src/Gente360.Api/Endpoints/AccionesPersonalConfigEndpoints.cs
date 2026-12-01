using Gente360.Api.Seguridad;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Configuracion de acciones de personal: cadenas de aprobacion (con pasos ordenados) y tipos de accion.
/// Todo exige el permiso acciones-personal.configurar.
/// </summary>
public static class AccionesPersonalConfigEndpoints
{
    public const string Recurso = "acciones-personal";
    public const string Accion = "configurar";

    public sealed record PasoDto(int Orden, long AprobadorPersonaId);
    public sealed record TipoAprobacionAlta(string? Nombre, bool? Activo);
    public sealed record TipoAprobacionDto(long Id, string Nombre, bool Activo, IReadOnlyList<PasoDto> Pasos);
    public sealed record TipoAccionAlta(string? Nombre, string? Codigo, string? Clase, long? TipoAprobacionId, bool? Activo);
    public sealed record TipoAccionDto(long Id, string Nombre, string Codigo, string Clase, long TipoAprobacionId, bool Activo);

    public static void MapAccionesPersonalConfig(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/acciones-personal/config").RequireAuthorization().RequierePermiso(Recurso, Accion);

        // ---- Tipos de aprobacion ----
        g.MapGet("/tipos-aprobacion", async (ContextoInstitucionPeticion ctx, ITipoAprobacionRepositorio repo, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var res = new List<TipoAprobacionDto>();
            foreach (var t in await repo.ListarAsync(inst, false, ct))
            {
                var det = await repo.ObtenerAsync(inst, t.Id, ct);
                res.Add(DtoAprob(t, det?.Pasos ?? []));
            }
            return Results.Ok(res);
        });

        g.MapPost("/tipos-aprobacion", async (TipoAprobacionAlta a, ContextoInstitucionPeticion ctx, ITipoAprobacionRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (ValidarNombre(a.Nombre) is { } err) return err;
            var t = new TipoAprobacion { InstitucionId = ctx.InstitucionId!.Value, Nombre = a.Nombre!.Trim(), Activo = a.Activo ?? true };
            await repo.CrearAsync(t, usuario.UsuarioId ?? 0, ct);
            return Results.Created($"/acciones-personal/config/tipos-aprobacion/{t.Id}", DtoAprob(t, []));
        });

        g.MapPut("/tipos-aprobacion/{id:long}", async (long id, TipoAprobacionAlta a, ContextoInstitucionPeticion ctx,
            ITipoAprobacionRepositorio repo, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var actual = await repo.ObtenerAsync(inst, id, ct);
            if (actual is null) return Results.NotFound();
            if (ValidarNombre(a.Nombre) is { } err) return err;
            var t = actual.Value.Tipo;
            t.Nombre = a.Nombre!.Trim();
            t.Activo = a.Activo ?? t.Activo;
            await repo.ActualizarAsync(t, usuario.UsuarioId ?? 0, ct);
            return Results.Ok(DtoAprob(t, actual.Value.Pasos));
        });

        g.MapPut("/tipos-aprobacion/{id:long}/pasos", async (long id, List<PasoDto>? pasos, ContextoInstitucionPeticion ctx,
            ITipoAprobacionRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (await repo.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();
            pasos ??= [];
            if (pasos.Any(p => p.Orden < 1))
                return Invalido("pasos", "El orden de cada paso debe ser 1 o mayor.");
            if (pasos.GroupBy(p => (p.Orden, p.AprobadorPersonaId)).Any(x => x.Count() > 1))
                return Invalido("pasos", "Una persona no puede repetirse en el mismo nivel.");
            foreach (var pid in pasos.Select(p => p.AprobadorPersonaId).Distinct())
                if (await personas.ObtenerAsync(inst, pid, ct) is null)
                    return Invalido("pasos", $"La persona aprobadora {pid} no existe en la instituci\u00f3n.");
            var ordenados = pasos.OrderBy(p => p.Orden).ThenBy(p => p.AprobadorPersonaId).ToList();
            await repo.ReemplazarPasosAsync(inst, id, ordenados.Select(p => (p.Orden, p.AprobadorPersonaId)).ToList(), usuario.UsuarioId ?? 0, ct);
            var det = (await repo.ObtenerAsync(inst, id, ct))!.Value;
            return Results.Ok(DtoAprob(det.Tipo, det.Pasos));
        });

        // ---- Tipos de accion ----
        g.MapGet("/tipos-accion", async (bool? soloActivos, ContextoInstitucionPeticion ctx, ITipoAccionPersonalRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ctx.InstitucionId!.Value, soloActivos ?? false, ct)).Select(DtoAccion)));

        g.MapPost("/tipos-accion", async (TipoAccionAlta a, ContextoInstitucionPeticion ctx, ITipoAccionPersonalRepositorio repo,
            ITipoAprobacionRepositorio aprob, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (await Validar(a, inst, aprob, ct) is { } err) return err;
            Enum.TryParse<ClaseMovimiento>(a.Clase!.Trim(), true, out var clase);
            var t = new TipoAccionPersonal
            {
                InstitucionId = inst, Nombre = a.Nombre!.Trim(), Codigo = a.Codigo!.Trim(), Clase = clase,
                TipoAprobacionId = a.TipoAprobacionId!.Value, Activo = a.Activo ?? true,
            };
            if (await Duplicado(repo, inst, null, t.Codigo, ct) is { } dup) return dup;
            return await Guardar(async () =>
            {
                await repo.CrearAsync(t, usuario.UsuarioId ?? 0, ct);
                return Results.Created($"/acciones-personal/config/tipos-accion/{t.Id}", DtoAccion(t));
            });
        });

        g.MapPut("/tipos-accion/{id:long}", async (long id, TipoAccionAlta a, ContextoInstitucionPeticion ctx, ITipoAccionPersonalRepositorio repo,
            ITipoAprobacionRepositorio aprob, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var actual = await repo.ObtenerAsync(inst, id, ct);
            if (actual is null) return Results.NotFound();
            if (await Validar(a, inst, aprob, ct) is { } err) return err;
            Enum.TryParse<ClaseMovimiento>(a.Clase!.Trim(), true, out var clase);
            var codigo = a.Codigo!.Trim();
            if (await Duplicado(repo, inst, id, codigo, ct) is { } dup) return dup;
            actual.Nombre = a.Nombre!.Trim();
            actual.Codigo = codigo;
            actual.Clase = clase;
            actual.TipoAprobacionId = a.TipoAprobacionId!.Value;
            actual.Activo = a.Activo ?? actual.Activo;
            return await Guardar(async () =>
            {
                await repo.ActualizarAsync(actual, usuario.UsuarioId ?? 0, ct);
                return Results.Ok(DtoAccion(actual));
            });
        });
    }

    public static TipoAprobacionDto DtoAprob(TipoAprobacion t, IEnumerable<PasoAprobacionTipo> pasos) =>
        new(t.Id, t.Nombre, t.Activo, pasos.Select(p => new PasoDto(p.Orden, p.AprobadorPersonaId)).ToList());

    public static TipoAccionDto DtoAccion(TipoAccionPersonal t) =>
        new(t.Id, t.Nombre, t.Codigo, t.Clase.ToString(), t.TipoAprobacionId, t.Activo);

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    private static IResult? ValidarNombre(string? nombre) =>
        string.IsNullOrWhiteSpace(nombre) || nombre.Trim().Length > 200
            ? Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).")
            : null;

    private static async Task<IResult?> Validar(TipoAccionAlta a, long inst, ITipoAprobacionRepositorio aprob, CancellationToken ct)
    {
        if (ValidarNombre(a.Nombre) is { } err) return err;
        if (string.IsNullOrWhiteSpace(a.Codigo) || a.Codigo.Trim().Length > 50)
            return Invalido("codigo", "El c\u00f3digo es obligatorio (m\u00e1ximo 50 caracteres).");
        var txt = a.Clase?.Trim();
        if (!Enum.TryParse<ClaseMovimiento>(txt, true, out var clase) || !Enum.IsDefined(clase) || int.TryParse(txt, out _))
            return Invalido("clase", "La clase de movimiento no es v\u00e1lida.");
        if (a.TipoAprobacionId is null || await aprob.ObtenerAsync(inst, a.TipoAprobacionId.Value, ct) is null)
            return Invalido("tipoAprobacionId", "El tipo de aprobaci\u00f3n no existe en la instituci\u00f3n.");
        return null;
    }

    private static async Task<IResult?> Duplicado(ITipoAccionPersonalRepositorio repo, long inst, long? propioId, string codigo, CancellationToken ct)
    {
        var otros = await repo.ListarAsync(inst, false, ct);
        return otros.Any(x => x.Id != propioId && string.Equals(x.Codigo, codigo, StringComparison.OrdinalIgnoreCase))
            ? Results.Conflict(new { error = "Ya existe un tipo de acci\u00f3n con ese c\u00f3digo." })
            : null;
    }

    private static async Task<IResult> Guardar(Func<Task<IResult>> ok)
    {
        try
        {
            return await ok();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { error = "Ya existe un registro con esos datos." });
        }
    }
}
