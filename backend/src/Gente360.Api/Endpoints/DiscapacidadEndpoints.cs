using Gente360.Api.Seguridad;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Condicion de discapacidad (Ley 7600), dato confidencial. Lectura = discapacidad.ver; escritura = discapacidad.gestionar.
/// Ambas ademas acotadas por alcance de poblacion (fuera de alcance = 404, no revela existencia). Cierra en falso: sin
/// institucion, sin actor o sin permiso responde 403.
/// </summary>
public static class DiscapacidadEndpoints
{
    public const string Recurso = "discapacidad";

    public sealed record CondicionAlta(bool? TieneDiscapacidad, string? Tipo, string? Descripcion, string? AjustesRazonables);

    public sealed record CondicionDto(bool TieneDiscapacidad, string? Tipo, string? Descripcion, string? AjustesRazonables,
        long? DocumentoDictamenId, string Confidencialidad, DateTimeOffset FechaActualizacion);

    public static CondicionDto Dto(CondicionDiscapacidad c) => new(c.TieneDiscapacidad, c.Tipo, c.Descripcion, c.AjustesRazonables,
        c.DocumentoDictamenId, c.Confidencialidad, c.FechaActualizacion);

    public static void MapDiscapacidad(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}/discapacidad").RequireAuthorization();

        g.MapGet("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            ICondicionDiscapacidadRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorCon(http, ctx, "ver", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, http.RequestServices.GetRequiredService<IAlcancePoblacion>(), ct)
                || await personas.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();
            return await repo.ObtenerDePersonaAsync(inst, id, ct) is { } c ? Results.Ok(Dto(c)) : Results.NotFound();
        });

        g.MapPut("", async (long id, CondicionAlta dto, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            ICondicionDiscapacidadRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorCon(http, ctx, "gestionar", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, http.RequestServices.GetRequiredService<IAlcancePoblacion>(), ct)
                || await personas.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();

            if (dto.TieneDiscapacidad is not { } tiene) return Invalido("tieneDiscapacidad", "Indic\u00e1 si la persona tiene una condici\u00f3n de discapacidad.");
            var tipo = Limpio(dto.Tipo)?.ToLowerInvariant();
            if (tipo is not null && !TipoDiscapacidad.Validos.Contains(tipo))
                return Invalido("tipo", "El tipo de discapacidad no es v\u00e1lido.");
            if (tiene && tipo is null) return Invalido("tipo", "El tipo de discapacidad es obligatorio.");
            var descripcion = Limpio(dto.Descripcion);
            var ajustes = Limpio(dto.AjustesRazonables);
            if (descripcion?.Length > 1000) return Invalido("descripcion", "M\u00e1ximo 1000 caracteres.");
            if (ajustes?.Length > 2000) return Invalido("ajustesRazonables", "M\u00e1ximo 2000 caracteres.");

            // Si declara que no tiene condicion, no se conserva detalle alguno.
            var c = new CondicionDiscapacidad
            {
                PersonaId = id, TieneDiscapacidad = tiene,
                Tipo = tiene ? tipo : null, Descripcion = tiene ? descripcion : null, AjustesRazonables = tiene ? ajustes : null,
            };
            await repo.GuardarAsync(inst, c, actor.Id, ct);
            return Results.NoContent();
        });
    }

    private static async Task<Usuario?> ActorCon(HttpContext http, ContextoInstitucionPeticion ctx, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null } && actor.InstitucionId == inst
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion) ? actor : null;
    }

    private static string? Limpio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] }, statusCode: StatusCodes.Status422UnprocessableEntity);
}
