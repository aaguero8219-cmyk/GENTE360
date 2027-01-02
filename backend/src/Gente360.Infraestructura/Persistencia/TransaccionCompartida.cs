using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Gente360.Infraestructura.Persistencia;

/// <summary>
/// Inc 38: una sola transacción para los dos contextos. La abre <see cref="Gente360DbContext"/> (al abrir la conexión el
/// <see cref="InstitucionConnectionInterceptor"/> fija <c>app.institucion_id</c>); sobre esa MISMA conexión ya abierta se monta un
/// <see cref="PlanillasDbContext"/> efímero que se enlista en la transacción. Como la conexión no se reabre, la institución fijada
/// sigue rigiendo el RLS de <c>planilla.*</c>, con o sin usuario (sirve igual para el callback de RÚBRICA).
/// </summary>
public static class TransaccionCompartida
{
    /// <summary>
    /// Contexto de planillas sobre la MISMA conexión y transacción abiertas de <paramref name="general"/>. Lanza
    /// <see cref="InvalidOperationException"/> si <paramref name="general"/> no tiene transacción abierta. El llamador lo dispone
    /// (<c>await using</c>); la conexión sigue siendo de <paramref name="general"/> (el contexto efímero no la cierra).
    /// </summary>
    public static async Task<PlanillasDbContext> PlanillasAsync(Gente360DbContext general, CancellationToken ct)
    {
        var tx = general.Database.CurrentTransaction
            ?? throw new InvalidOperationException("TransaccionCompartida requiere una transaccion abierta en Gente360DbContext.");
        var conexion = general.Database.GetDbConnection();
        var opciones = new DbContextOptionsBuilder<PlanillasDbContext>()
            .UseNpgsql(conexion, n => n.MigrationsHistoryTable(PlanillasDbContext.TablaHistorial, PlanillasDbContext.Esquema))
            .Options;
        var planillas = new PlanillasDbContext(opciones);
        try
        {
            await planillas.Database.UseTransactionAsync(tx.GetDbTransaction(), ct);
            return planillas;
        }
        catch
        {
            await planillas.DisposeAsync();
            throw;
        }
    }
}
