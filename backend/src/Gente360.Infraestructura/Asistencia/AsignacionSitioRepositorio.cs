using Gente360.Dominio.Asistencia;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Asistencia;

public sealed class AsignacionSitioRepositorio(Gente360DbContext db) : IAsignacionSitioRepositorio
{
    // Doble barrera: filtra por InstitucionId ademas de la RLS. Vigencia semiabierta [desde, hasta).
    public Task<AsignacionSitio?> VigentePorPersonaAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default) =>
        db.AsignacionesSitio.AsNoTracking().Where(a => a.InstitucionId == inst && a.PersonaId == personaId
            && a.VigenciaDesde <= fecha && (a.VigenciaHasta == null || a.VigenciaHasta > fecha))
            .OrderByDescending(a => a.VigenciaDesde).FirstOrDefaultAsync(ct);

    public Task<AsignacionSitio?> VigentePorUnidadAsync(long inst, long unidadId, DateOnly fecha, CancellationToken ct = default) =>
        db.AsignacionesSitio.AsNoTracking().Where(a => a.InstitucionId == inst && a.UnidadId == unidadId
            && a.VigenciaDesde <= fecha && (a.VigenciaHasta == null || a.VigenciaHasta > fecha))
            .OrderByDescending(a => a.VigenciaDesde).FirstOrDefaultAsync(ct);

    public async Task<AsignacionSitio> AsignarAsync(long inst, AsignacionSitio datos, CancellationToken ct = default)
    {
        if ((datos.UnidadId is null) == (datos.PersonaId is null))
            throw new ArgumentException("Debe indicar exactamente uno de UnidadId o PersonaId.", nameof(datos));
        datos.InstitucionId = inst;
        db.AsignacionesSitio.Add(datos);
        await db.SaveChangesAsync(ct);
        return datos;
    }
}
