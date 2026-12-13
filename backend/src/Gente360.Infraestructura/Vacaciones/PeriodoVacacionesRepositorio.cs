using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Vacaciones;

public sealed class PeriodoVacacionesRepositorio(Gente360DbContext db) : IPeriodoVacacionesRepositorio
{
    public async Task<IReadOnlyList<PeriodoVacaciones>> AsegurarAsync(long inst, long personaId, IReadOnlyList<PeriodoCalculado> calculados, CancellationToken ct = default)
    {
        var existentes = await db.PeriodosVacaciones
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId).ToListAsync(ct);
        var cambios = false;
        foreach (var c in calculados)
        {
            var fila = existentes.FirstOrDefault(x => x.AnioOrdinal == c.AnioOrdinal);
            if (fila is null)
            {
                db.PeriodosVacaciones.Add(new PeriodoVacaciones
                {
                    InstitucionId = inst, PersonaId = personaId, AnioOrdinal = c.AnioOrdinal,
                    FechaInicio = c.FechaInicio, FechaFin = c.FechaFin, Devengado = c.Devengado, Cerrado = c.Cerrado,
                });
                cambios = true;
            }
            else if (c.Cerrado && !fila.Cerrado)
            {
                fila.FechaFin = c.FechaFin;
                fila.Devengado = c.Devengado;
                fila.Cerrado = true;
                cambios = true;
            }
        }
        if (cambios) await db.SaveChangesAsync(ct);
        return await db.PeriodosVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId)
            .OrderBy(x => x.AnioOrdinal).ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<long, (decimal Consumido, decimal Reintegrado)>> MovimientosPorPeriodoAsync(long inst, long personaId, CancellationToken ct = default)
    {
        var filas = await (from m in db.MovimientosVacaciones.AsNoTracking()
                           join p in db.PeriodosVacaciones.AsNoTracking() on m.PeriodoId equals p.Id
                           where m.InstitucionId == inst && p.InstitucionId == inst && p.PersonaId == personaId && !m.Anulado
                           group m by new { m.PeriodoId, m.Tipo } into g
                           select new { g.Key.PeriodoId, g.Key.Tipo, Suma = g.Sum(x => x.Dias) }).ToListAsync(ct);
        return filas.GroupBy(f => f.PeriodoId).ToDictionary(
            g => g.Key,
            g => (g.Where(x => x.Tipo == TipoMovimiento.Consumo).Sum(x => x.Suma),
                  g.Where(x => x.Tipo == TipoMovimiento.Reintegro).Sum(x => x.Suma)));
    }
}
