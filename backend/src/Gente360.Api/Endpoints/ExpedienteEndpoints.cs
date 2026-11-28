using Gente360.Api.Seguridad;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>Vista 360 del expediente y linea de tiempo (solo lectura). Requiere personas.ver.</summary>
public static class ExpedienteEndpoints
{
    public const string Recurso = "personas";

    public static void MapExpediente(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}").RequireAuthorization();

        g.MapGet("/expediente", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IExpedienteConsulta consulta, CancellationToken ct) =>
        {
            if (await Autorizar(http, ctx, ct) is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            return await consulta.ObtenerResumenAsync(inst, id, ct) is { } r ? Results.Ok(r) : Results.NotFound();
        });

        g.MapGet("/linea-tiempo", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IExpedienteConsulta consulta, CancellationToken ct) =>
        {
            if (await Autorizar(http, ctx, ct) is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            return await consulta.ObtenerLineaTiempoAsync(inst, id, ct) is { } r ? Results.Ok(r) : Results.NotFound();
        });
    }

    private static async Task<long?> Autorizar(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null }
            || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, "ver")) return null;
        return ctx.InstitucionId.Value;
    }
}
