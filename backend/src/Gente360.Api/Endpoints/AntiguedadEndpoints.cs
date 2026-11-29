using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>Antiguedad de una persona a una fecha de corte (dias naturales, descontando licencias sin goce). Requiere personas.ver.</summary>
public static class AntiguedadEndpoints
{
    public const string Recurso = "personas";

    public sealed record AntiguedadDto(
        long PersonaId, DateOnly FechaBase, DateOnly FechaCorte, int Anios, int Meses, int Semanas, int Dias,
        int DiasTotales, int DiasNoComputables);

    public static void MapAntiguedad(this IEndpointRouteBuilder app)
    {
        app.MapGet("/personas/{id:long}/antiguedad", async (long id, DateOnly? fecha, HttpContext http,
            ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, IPeriodoNoComputableRepositorio periodos,
            IReloj reloj, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null }
                || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, "ver"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var inst = ctx.InstitucionId.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct)) return Results.NotFound();
            var corte = fecha ?? reloj.HoyCR();
            var a = CalculadoraAntiguedad.Calcular(persona.FechaBaseAntiguedad, corte, await periodos.ListarAsync(inst, id, ct));
            return Results.Ok(new AntiguedadDto(id, persona.FechaBaseAntiguedad, corte, a.Anios, a.Meses, a.Semanas, a.Dias,
                a.DiasTotales, a.DiasNoComputables));
        }).RequireAuthorization();
    }
}
