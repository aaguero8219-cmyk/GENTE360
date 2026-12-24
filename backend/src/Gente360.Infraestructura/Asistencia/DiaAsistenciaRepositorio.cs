using Gente360.Dominio.Asistencia;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Asistencia;

public sealed class DiaAsistenciaRepositorio(Gente360DbContext db) : IDiaAsistenciaRepositorio
{
    // Doble barrera: filtra por InstitucionId ademas de la RLS.
    public async Task UpsertAsync(long inst, DiaAsistencia d, CancellationToken ct = default)
    {
        var e = await db.DiasAsistencia.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.PersonaId == d.PersonaId && x.Fecha == d.Fecha, ct);
        if (e is null)
        {
            d.InstitucionId = inst;
            db.DiasAsistencia.Add(d);
        }
        else
        {
            e.Estado = d.Estado;
            e.HoraEntradaEfectiva = d.HoraEntradaEfectiva;
            e.HoraSalidaEfectiva = d.HoraSalidaEfectiva;
            e.MinutosTarde = d.MinutosTarde;
            e.MinutosSalidaTemprana = d.MinutosSalidaTemprana;
            e.Justificado = d.Justificado;
            e.Cobertura = d.Cobertura;
            e.Procesado = d.Procesado;
        }
        await db.SaveChangesAsync(ct);
    }

    public Task<DiaAsistencia?> ObtenerAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default) =>
        db.DiasAsistencia.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.PersonaId == personaId && x.Fecha == fecha, ct);

    public async Task<IReadOnlyList<DiaAsistencia>> DeRangoAsync(long inst, IReadOnlyCollection<long> personaIds, DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        var ids = personaIds.ToList();
        return await db.DiasAsistencia.AsNoTracking()
            .Where(x => x.InstitucionId == inst && ids.Contains(x.PersonaId) && x.Fecha >= desde && x.Fecha <= hasta)
            .OrderBy(x => x.Fecha).ThenBy(x => x.PersonaId).ToListAsync(ct);
    }
}
