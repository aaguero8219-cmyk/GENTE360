using Gente360.Api.Seguridad;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Configuracion de horas extra: parametros de calculo (una fila por institucion) y cadena de aprobacion
/// parametrizable (con pasos ordenados). Todo exige el permiso horas-extra.configurar.
/// </summary>
public static class HorasExtraConfigEndpoints
{
    public const string Recurso = "horas-extra";
    public const string Accion = "configurar";

    public sealed record PasoDto(int Orden, long AprobadorPersonaId);
    public sealed record CadenaAlta(string? Nombre, string? Codigo, bool? Activo);
    public sealed record CadenaDto(long Id, string Nombre, string Codigo, bool Activo, IReadOnlyList<PasoDto> Pasos);
    public sealed record ParametrosDto(int DivisorHoras, decimal FactorOrdinaria, decimal FactorFeriadoDescanso, int TopeHorasDia, long? TipoAprobacionId);

    public static void MapHorasExtraConfig(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/horas-extra/config").RequireAuthorization().RequierePermiso(Recurso, Accion);

        // ---- Parametros de calculo ----
        g.MapGet("/parametros", async (ContextoInstitucionPeticion ctx, IParametrosHoraExtraRepositorio repo, CancellationToken ct) =>
            Results.Ok(DtoParam(await repo.ObtenerOEfimeroAsync(ctx.InstitucionId!.Value, ct))));

        g.MapPut("/parametros", async (ParametrosDto a, ContextoInstitucionPeticion ctx, IParametrosHoraExtraRepositorio repo,
            ICadenaHorasExtraRepositorio cadenas, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (a.DivisorHoras < 1 || a.DivisorHoras > 1000)
                return Invalido("divisorHoras", "El divisor debe estar entre 1 y 1000.");
            if (a.FactorOrdinaria <= 0 || a.FactorOrdinaria > 10)
                return Invalido("factorOrdinaria", "El factor de hora ordinaria debe ser mayor que 0 y no superar 10.");
            if (a.FactorFeriadoDescanso <= 0 || a.FactorFeriadoDescanso > 10)
                return Invalido("factorFeriadoDescanso", "El factor de feriado o descanso debe ser mayor que 0 y no superar 10.");
            if (a.TopeHorasDia < 1 || a.TopeHorasDia > 24)
                return Invalido("topeHorasDia", "El tope de horas por d\u00eda debe estar entre 1 y 24.");
            if (a.TipoAprobacionId is { } tid && await cadenas.ObtenerAsync(inst, tid, ct) is null)
                return Invalido("tipoAprobacionId", "La cadena de aprobaci\u00f3n no existe en la instituci\u00f3n.");
            var p = new ParametrosHoraExtra
            {
                InstitucionId = inst, DivisorHoras = a.DivisorHoras, FactorOrdinaria = a.FactorOrdinaria,
                FactorFeriadoDescanso = a.FactorFeriadoDescanso, TopeHorasDia = a.TopeHorasDia, TipoAprobacionId = a.TipoAprobacionId,
            };
            await repo.GuardarAsync(inst, p, usuario.UsuarioId ?? 0, ct);
            return Results.Ok(DtoParam(await repo.ObtenerOEfimeroAsync(inst, ct)));
        });

        // ---- Cadenas de aprobacion ----
        g.MapGet("/cadenas", async (bool? soloActivas, ContextoInstitucionPeticion ctx, ICadenaHorasExtraRepositorio repo, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var res = new List<CadenaDto>();
            foreach (var t in await repo.ListarAsync(inst, soloActivas ?? false, ct))
            {
                var det = await repo.ObtenerAsync(inst, t.Id, ct);
                res.Add(DtoCadena(t, det?.Pasos ?? []));
            }
            return Results.Ok(res);
        });

        g.MapPost("/cadenas", async (CadenaAlta a, ContextoInstitucionPeticion ctx, ICadenaHorasExtraRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (Validar(a) is { } err) return err;
            var t = new TipoAprobacionHorasExtra { InstitucionId = inst, Nombre = a.Nombre!.Trim(), Codigo = a.Codigo!.Trim(), Activo = a.Activo ?? true };
            if (await Duplicado(repo, inst, null, t.Codigo, ct) is { } dup) return dup;
            return await Guardar(async () =>
            {
                await repo.CrearAsync(t, usuario.UsuarioId ?? 0, ct);
                return Results.Created($"/horas-extra/config/cadenas/{t.Id}", DtoCadena(t, []));
            });
        });

        g.MapPut("/cadenas/{id:long}", async (long id, CadenaAlta a, ContextoInstitucionPeticion ctx,
            ICadenaHorasExtraRepositorio repo, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var actual = await repo.ObtenerAsync(inst, id, ct);
            if (actual is null) return Results.NotFound();
            if (Validar(a) is { } err) return err;
            var codigo = a.Codigo!.Trim();
            if (await Duplicado(repo, inst, id, codigo, ct) is { } dup) return dup;
            var t = actual.Value.Tipo;
            t.Nombre = a.Nombre!.Trim();
            t.Codigo = codigo;
            t.Activo = a.Activo ?? t.Activo;
            return await Guardar(async () =>
            {
                await repo.ActualizarAsync(t, usuario.UsuarioId ?? 0, ct);
                return Results.Ok(DtoCadena(t, actual.Value.Pasos));
            });
        });

        g.MapPut("/cadenas/{id:long}/pasos", async (long id, List<PasoDto>? pasos, ContextoInstitucionPeticion ctx,
            ICadenaHorasExtraRepositorio repo, IPersonaRepositorio personas, IContextoUsuario usuario, CancellationToken ct) =>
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
            return Results.Ok(DtoCadena(det.Tipo, det.Pasos));
        });
    }

    public static ParametrosDto DtoParam(ParametrosHoraExtra p) =>
        new(p.DivisorHoras, p.FactorOrdinaria, p.FactorFeriadoDescanso, p.TopeHorasDia, p.TipoAprobacionId);

    public static CadenaDto DtoCadena(TipoAprobacionHorasExtra t, IEnumerable<PasoAprobacionHorasExtra> pasos) =>
        new(t.Id, t.Nombre, t.Codigo, t.Activo, pasos.Select(p => new PasoDto(p.Orden, p.AprobadorPersonaId)).ToList());

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    private static IResult? Validar(CadenaAlta a)
    {
        if (string.IsNullOrWhiteSpace(a.Nombre) || a.Nombre.Trim().Length > 200)
            return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).");
        if (string.IsNullOrWhiteSpace(a.Codigo) || a.Codigo.Trim().Length > 50)
            return Invalido("codigo", "El c\u00f3digo es obligatorio (m\u00e1ximo 50 caracteres).");
        return null;
    }

    private static async Task<IResult?> Duplicado(ICadenaHorasExtraRepositorio repo, long inst, long? propioId, string codigo, CancellationToken ct)
    {
        var otros = await repo.ListarAsync(inst, false, ct);
        return otros.Any(x => x.Id != propioId && string.Equals(x.Codigo, codigo, StringComparison.OrdinalIgnoreCase))
            ? Results.Conflict(new { error = "Ya existe una cadena con ese c\u00f3digo." })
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
