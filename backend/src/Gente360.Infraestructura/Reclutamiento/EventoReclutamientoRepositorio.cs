using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Reclutamiento;

public sealed class EventoReclutamientoRepositorio(Gente360DbContext db) : IEventoReclutamientoRepositorio
{
    public Task<bool> YaRegistradoAsync(long inst, string eventoId, CancellationToken ct) =>
        db.Set<EventoReclutamientoRecibido>().AsNoTracking().AnyAsync(e => e.InstitucionId == inst && e.EventoId == eventoId, ct);

    // INSERT ... ON CONFLICT DO NOTHING: atomico ante avisos concurrentes con el mismo id.
    public async Task<bool> RegistrarSiNuevoAsync(long inst, string eventoId, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var n = await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO evento_reclutamiento_recibido (institucion_id, evento_id, recibido) VALUES ({inst}, {eventoId}, {ahora}) ON CONFLICT (institucion_id, evento_id) DO NOTHING", ct);
        return n > 0;
    }
}
