using Gente360.Api.Seguridad;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Configuracion de tipos de incapacidad. Lectura y escritura exigen el permiso incapacidades.configurar.
/// </summary>
public static class IncapacidadesConfigEndpoints
{
    public const string Recurso = "incapacidades";
    public const string Accion = "configurar";

    public sealed record TipoAlta(string? Nombre, string? Codigo, string? Emisora, decimal? PorcentajeSubsidio,
        int? DiasComplemento, bool? CuentaAntiguedad, bool? Activo);
    public sealed record TipoDto(long Id, string Nombre, string Codigo, string Emisora, decimal? PorcentajeSubsidio,
        int? DiasComplemento, bool CuentaAntiguedad, bool Activo);

    public static void MapIncapacidadesConfig(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/incapacidades/config/tipos").RequireAuthorization().RequierePermiso(Recurso, Accion);

        g.MapGet("/", async (bool? soloActivos, ContextoInstitucionPeticion ctx, ITipoIncapacidadRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ctx.InstitucionId!.Value, soloActivos ?? false, ct)).Select(Dto)));

        g.MapPost("/", async (TipoAlta a, ContextoInstitucionPeticion ctx, ITipoIncapacidadRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (Validar(a, out var emisora) is { } err) return err;
            var inst = ctx.InstitucionId!.Value;
            if (await Duplicado(repo, inst, null, a, ct) is { } dup) return dup;
            var t = new TipoIncapacidad
            {
                InstitucionId = inst, Nombre = a.Nombre!.Trim(), Codigo = a.Codigo!.Trim(), Emisora = emisora,
                PorcentajeSubsidio = a.PorcentajeSubsidio, DiasComplemento = a.DiasComplemento,
                CuentaAntiguedad = a.CuentaAntiguedad ?? true, Activo = a.Activo ?? true,
            };
            return await Guardar(async () =>
            {
                await repo.CrearAsync(t, usuario.UsuarioId ?? 0, ct);
                return Results.Created($"/incapacidades/config/tipos/{t.Id}", Dto(t));
            });
        });

        g.MapPut("/{id:long}", async (long id, TipoAlta a, ContextoInstitucionPeticion ctx, ITipoIncapacidadRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var actual = await repo.ObtenerAsync(inst, id, ct);
            if (actual is null) return Results.NotFound();
            if (Validar(a, out var emisora) is { } err) return err;
            if (await Duplicado(repo, inst, id, a, ct) is { } dup) return dup;
            actual.Nombre = a.Nombre!.Trim();
            actual.Codigo = a.Codigo!.Trim();
            actual.Emisora = emisora;
            actual.PorcentajeSubsidio = a.PorcentajeSubsidio;
            actual.DiasComplemento = a.DiasComplemento;
            actual.CuentaAntiguedad = a.CuentaAntiguedad ?? actual.CuentaAntiguedad;
            actual.Activo = a.Activo ?? actual.Activo;
            return await Guardar(async () =>
            {
                await repo.ActualizarAsync(actual, usuario.UsuarioId ?? 0, ct);
                return Results.Ok(Dto(actual));
            });
        });
    }

    private static TipoDto Dto(TipoIncapacidad t) => new(t.Id, t.Nombre, t.Codigo, t.Emisora.ToString(),
        t.PorcentajeSubsidio, t.DiasComplemento, t.CuentaAntiguedad, t.Activo);

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    private static IResult? Validar(TipoAlta a, out EmisoraIncapacidad emisora)
    {
        emisora = default;
        if (string.IsNullOrWhiteSpace(a.Nombre) || a.Nombre.Trim().Length > 200)
            return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).");
        if (string.IsNullOrWhiteSpace(a.Codigo) || a.Codigo.Trim().Length > 50)
            return Invalido("codigo", "El c\u00f3digo es obligatorio (m\u00e1ximo 50 caracteres).");
        if (!Enum.TryParse(a.Emisora?.Trim(), true, out emisora) || !Enum.IsDefined(emisora)
            || int.TryParse(a.Emisora?.Trim(), out _))
            return Invalido("emisora", "La emisora debe ser CCSS o INS.");
        if (a.PorcentajeSubsidio is < 0 or > 100)
            return Invalido("porcentajeSubsidio", "El porcentaje de subsidio debe estar entre 0 y 100.");
        if (a.DiasComplemento is < 0)
            return Invalido("diasComplemento", "Los d\u00edas de complemento no pueden ser negativos.");
        return null;
    }

    private static async Task<IResult?> Duplicado(ITipoIncapacidadRepositorio repo, long inst, long? propioId, TipoAlta a, CancellationToken ct)
    {
        var nombre = a.Nombre!.Trim();
        var codigo = a.Codigo!.Trim();
        var otros = (await repo.ListarAsync(inst, false, ct)).Where(x => x.Id != propioId).ToList();
        if (otros.Any(x => string.Equals(x.Nombre, nombre, StringComparison.OrdinalIgnoreCase)))
            return Results.Conflict(new { error = "Ya existe un tipo de incapacidad con ese nombre." });
        if (otros.Any(x => string.Equals(x.Codigo, codigo, StringComparison.OrdinalIgnoreCase)))
            return Results.Conflict(new { error = "Ya existe un tipo de incapacidad con ese c\u00f3digo." });
        return null;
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
