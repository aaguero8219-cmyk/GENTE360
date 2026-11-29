using Gente360.Api.Seguridad;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Vista 360 del expediente y linea de tiempo (solo lectura). Requiere personas.ver y, ademas, que la persona este
/// dentro de la poblacion visible del actor (RF-SEG-02); fuera de ella = 404 (no se revela la existencia).
/// </summary>
public static class ExpedienteEndpoints
{
    public const string Recurso = "personas";

    public static void MapExpediente(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}").RequireAuthorization();

        g.MapGet("/expediente", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IExpedienteConsulta consulta, IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct) =>
        {
            if (await Autorizar(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await EnAlcance(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            return await consulta.ObtenerResumenAsync(inst, id, ct) is { } r ? Results.Ok(r) : Results.NotFound();
        });

        g.MapGet("/linea-tiempo", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IExpedienteConsulta consulta, IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct) =>
        {
            if (await Autorizar(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await EnAlcance(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            return await consulta.ObtenerLineaTiempoAsync(inst, id, ct) is { } r ? Results.Ok(r) : Results.NotFound();
        });
    }

    private static async Task<bool> EnAlcance(Usuario actor, long institucionId, long personaId,
        IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct)
    {
        var visible = await alcance.ResolverAsync(actor, institucionId, ct);
        if (visible.EsTotal) return true; // la existencia la resuelve la consulta (404 si no existe)
        return await personas.ObtenerAsync(institucionId, personaId, ct) is { } p && visible.Permite(p.UnidadId);
    }

    private static async Task<Usuario?> Autorizar(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, "ver") ? actor : null;
    }
}
