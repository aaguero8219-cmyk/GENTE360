using Gente360.Api.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Vacaciones;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Backfill de boletas de vacaciones anteriores al modelo por periodos (una institucion por llamada, la del contexto de la peticion).
/// Solo con el permiso <c>vacaciones:configurar</c> (RH administrador). <c>dryRun=true</c> (por defecto) calcula el reporte sin escribir;
/// para aplicar: <c>POST /vacaciones/backfill-periodos?dryRun=false</c>. Es idempotente: se puede repetir sin duplicar.
/// </summary>
public static class VacacionesBackfillEndpoints
{
    public static void MapVacacionesBackfill(this IEndpointRouteBuilder app)
    {
        app.MapPost("/vacaciones/backfill-periodos", async (bool? dryRun, HttpContext http, ContextoInstitucionPeticion ctx,
            BackfillVacacionesPeriodos backfill, CancellationToken ct) =>
        {
            if (await VacacionesEndpoints.ActorConPermiso(http, ctx, "vacaciones", "configurar", ct) is null)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var r = await backfill.EjecutarAsync(ctx.InstitucionId!.Value, dryRun ?? true, ct);
            return Results.Ok(new
            {
                dryRun = dryRun ?? true, r.PersonasConPeriodos, r.BoletasConvertidas,
                negativos = r.Negativos.Select(n => new { personaId = n.PersonaId, negativo = n.Negativo }),
            });
        }).RequireAuthorization();
    }
}
