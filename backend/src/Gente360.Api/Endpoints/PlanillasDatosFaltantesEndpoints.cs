using Gente360.Dominio.Comun;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Reporte de datos faltantes de la planilla (Inc 33.2, R14) dentro del grupo /planillas (modulo + planilla.ver). Solo informa;
/// el Inc 35 reutiliza <see cref="IReporteDatosFaltantes"/> antes de calcular. Los mensajes nunca llevan montos ni datos del
/// dependiente.
/// </summary>
public static class PlanillasDatosFaltantesEndpoints
{
    public static void MapPlanillasDatosFaltantes(this RouteGroupBuilder planillas) =>
        planillas.MapGet("/datos-faltantes", DatosFaltantesAsync);

    /// <summary>GET /planillas/datos-faltantes?fecha=&amp;periodoId= : con periodoId se usa su corte de novedades; sin nada, hoy.</summary>
    private static async Task<IResult> DatosFaltantesAsync(DateOnly? fecha, long? periodoId, IContextoInstitucion ctx, PlanillasDbContext db,
        IReporteDatosFaltantes reporte, IReloj reloj, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var dia = fecha ?? reloj.HoyCR();
        if (periodoId is { } pid)
        {
            var corte = await db.Periodos.AsNoTracking().Where(p => p.Id == pid && p.InstitucionId == inst)
                .Select(p => (DateOnly?)p.CorteNovedades).FirstOrDefaultAsync(ct);
            if (corte is null) return Results.NotFound();
            dia = corte.Value;
        }
        return Results.Ok(await reporte.GenerarAsync(inst, dia, ct));
    }
}
