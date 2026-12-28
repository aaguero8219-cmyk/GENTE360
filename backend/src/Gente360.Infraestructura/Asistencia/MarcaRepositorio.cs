using Gente360.Dominio.Asistencia;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Asistencia;

public sealed class MarcaRepositorio(Gente360DbContext db) : IMarcaRepositorio
{
    public async Task<Marca> RegistrarAsync(long inst, Marca marca, CancellationToken ct = default)
    {
        marca.InstitucionId = inst;
        db.Marcas.Add(marca);
        await db.SaveChangesAsync(ct);
        return marca;
    }

    // Doble barrera: filtra por InstitucionId ademas de la RLS.
    public async Task<IReadOnlyList<Marca>> DelDiaAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default) =>
        await db.Marcas.AsNoTracking().Where(m => m.InstitucionId == inst && m.PersonaId == personaId && m.Fecha == fecha)
            .OrderBy(m => m.Momento).ThenBy(m => m.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<Marca>> DeRangoAsync(long inst, IReadOnlyCollection<long> personaIds, DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        var ids = personaIds.ToList();
        return await db.Marcas.AsNoTracking()
            .Where(m => m.InstitucionId == inst && ids.Contains(m.PersonaId) && m.Fecha >= desde && m.Fecha <= hasta)
            .OrderBy(m => m.Momento).ThenBy(m => m.Id).ToListAsync(ct);
    }
}
