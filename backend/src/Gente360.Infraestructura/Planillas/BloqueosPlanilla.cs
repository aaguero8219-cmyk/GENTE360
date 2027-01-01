using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Planillas;

/// <summary>Candados de asesoría (de transacción) que serializan cambios de planilla por persona.</summary>
public static class BloqueosPlanilla
{
    /// <summary>
    /// <c>pg_advisory_xact_lock(hashtextextended('planilla.salario_global:' || inst || ':' || persona, 0))</c>: la MISMA llave que
    /// usa la regla del salario global, para que la aprobación de componentes, perfiles Global y acciones de escala de una persona
    /// no corran a la vez. Solo dentro de una transacción abierta (se libera al terminarla).
    /// </summary>
    public static Task BloquearPersonaAsync(PlanillasDbContext db, long inst, long personaId, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('planilla.salario_global:' || {0}::text || ':' || {1}::text, 0))",
            [inst, personaId], ct);
}
