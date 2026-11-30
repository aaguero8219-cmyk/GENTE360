using Gente360.Api.Seguridad;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Configuracion de tipos de permiso/licencia. Lectura: cualquier autenticado; escritura: permiso permisos.configurar.
/// </summary>
public static class PermisosConfigEndpoints
{
    public const string Recurso = "permisos";
    public const string Accion = "configurar";

    public sealed record TipoAlta(string? Nombre, string? Codigo, bool? ConGoce, UnidadMedidaPermiso? UnidadMedida,
        bool? AfectaAntiguedad, decimal? TopeAnual, bool? RequiereJustificacion, bool? Activo);
    public sealed record TipoDto(long Id, string Nombre, string Codigo, bool ConGoce, UnidadMedidaPermiso UnidadMedida,
        bool AfectaAntiguedad, decimal? TopeAnual, bool RequiereJustificacion, bool Activo);

    public static void MapPermisosConfig(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/permisos/config/tipos").RequireAuthorization().RequierePermisoEscritura(Recurso, Accion);

        g.MapGet("/", async (bool? soloActivos, ContextoInstitucionPeticion ctx, ITipoPermisoRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ctx.InstitucionId!.Value, soloActivos ?? false, ct)).Select(Dto)));

        g.MapPost("/", async (TipoAlta a, ContextoInstitucionPeticion ctx, ITipoPermisoRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (Validar(a) is { } err) return err;
            var inst = ctx.InstitucionId!.Value;
            if (await Duplicado(repo, inst, null, a, ct) is { } dup) return dup;
            var t = new TipoPermiso
            {
                InstitucionId = inst, Nombre = a.Nombre!.Trim(), Codigo = a.Codigo!.Trim(), ConGoce = a.ConGoce!.Value,
                UnidadMedida = a.UnidadMedida!.Value, AfectaAntiguedad = a.AfectaAntiguedad ?? false, TopeAnual = a.TopeAnual,
                RequiereJustificacion = a.RequiereJustificacion ?? false, Activo = a.Activo ?? true,
            };
            return await Guardar(async () =>
            {
                await repo.CrearAsync(t, usuario.UsuarioId ?? 0, ct);
                return Results.Created($"/permisos/config/tipos/{t.Id}", Dto(t));
            });
        });

        g.MapPut("/{id:long}", async (long id, TipoAlta a, ContextoInstitucionPeticion ctx, ITipoPermisoRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            var actual = await repo.ObtenerAsync(inst, id, ct);
            if (actual is null) return Results.NotFound();
            if (Validar(a) is { } err) return err;
            if (await Duplicado(repo, inst, id, a, ct) is { } dup) return dup;
            actual.Nombre = a.Nombre!.Trim();
            actual.Codigo = a.Codigo!.Trim();
            actual.ConGoce = a.ConGoce!.Value;
            actual.UnidadMedida = a.UnidadMedida!.Value;
            actual.AfectaAntiguedad = a.AfectaAntiguedad ?? false;
            actual.TopeAnual = a.TopeAnual;
            actual.RequiereJustificacion = a.RequiereJustificacion ?? false;
            actual.Activo = a.Activo ?? actual.Activo;
            return await Guardar(async () =>
            {
                await repo.ActualizarAsync(actual, usuario.UsuarioId ?? 0, ct);
                return Results.Ok(Dto(actual));
            });
        });
    }

    private static TipoDto Dto(TipoPermiso t) => new(t.Id, t.Nombre, t.Codigo, t.ConGoce, t.UnidadMedida,
        t.AfectaAntiguedad, t.TopeAnual, t.RequiereJustificacion, t.Activo);

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    private static IResult? Validar(TipoAlta a)
    {
        if (string.IsNullOrWhiteSpace(a.Nombre) || a.Nombre.Trim().Length > 200)
            return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).");
        if (string.IsNullOrWhiteSpace(a.Codigo) || a.Codigo.Trim().Length > 50)
            return Invalido("codigo", "El c\u00f3digo es obligatorio (m\u00e1ximo 50 caracteres).");
        if (a.ConGoce is null) return Invalido("conGoce", "Debe indicar si el permiso es con goce de salario.");
        if (a.UnidadMedida is null || !Enum.IsDefined(a.UnidadMedida.Value))
            return Invalido("unidadMedida", "La unidad de medida debe ser Dias u Horas.");
        if (a.TopeAnual is < 0) return Invalido("topeAnual", "El tope anual no puede ser negativo.");
        if (a.AfectaAntiguedad == true && (a.UnidadMedida != UnidadMedidaPermiso.Dias || a.ConGoce == true))
            return Invalido("afectaAntiguedad", "Solo los permisos medidos en d\u00edas y sin goce de salario pueden afectar la antig\u00fcedad.");
        return null;
    }

    private static async Task<IResult?> Duplicado(ITipoPermisoRepositorio repo, long inst, long? propioId, TipoAlta a, CancellationToken ct)
    {
        var nombre = a.Nombre!.Trim();
        var codigo = a.Codigo!.Trim();
        var otros = (await repo.ListarAsync(inst, false, ct)).Where(x => x.Id != propioId).ToList();
        if (otros.Any(x => string.Equals(x.Nombre, nombre, StringComparison.OrdinalIgnoreCase)))
            return Results.Conflict(new { error = "Ya existe un tipo de permiso con ese nombre." });
        if (otros.Any(x => string.Equals(x.Codigo, codigo, StringComparison.OrdinalIgnoreCase)))
            return Results.Conflict(new { error = "Ya existe un tipo de permiso con ese c\u00f3digo." });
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
