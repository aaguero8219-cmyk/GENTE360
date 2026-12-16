using Gente360.Api.Seguridad;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Lectura de los dependientes familiares ACTIVOS de una persona. Dato de nivel normal: basta personas.ver + alcance de
/// poblacion (fuera de alcance = 404). La escritura no esta aqui: se hace via actualizacion de datos (aprobada por RH).
/// </summary>
public static class DependientesEndpoints
{
    public sealed record DependienteDto(string Nombre, string TipoIdentificacion, string NumeroIdentificacion, string Parentesco,
        DateOnly? FechaNacimiento, bool EsCargaFamiliar, bool TieneDiscapacidad);

    public static DependienteDto Dto(DependienteFamiliar d) => new(d.Nombre, d.TipoIdentificacion, d.NumeroIdentificacion,
        d.Parentesco, d.FechaNacimiento, d.EsCargaFamiliar, d.TieneDiscapacidad);

    public static void MapDependientes(this IEndpointRouteBuilder app)
    {
        app.MapGet("/personas/{id:long}/dependientes", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IDependienteFamiliarRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
                || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "personas", "ver"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await personas.ObtenerAsync(inst, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct))
                return Results.NotFound();
            return Results.Ok((await repo.ListarActivosAsync(inst, id, ct)).Select(Dto));
        }).RequireAuthorization();

        app.MapGet("/me/dependientes", async (HttpContext http, ContextoInstitucionPeticion ctx, IDependienteFamiliarRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } personaId)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            return Results.Ok((await repo.ListarActivosAsync(inst, personaId, ct)).Select(Dto));
        }).RequireAuthorization();
    }
}
