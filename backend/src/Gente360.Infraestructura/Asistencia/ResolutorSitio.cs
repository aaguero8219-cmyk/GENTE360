using Gente360.Dominio.Asistencia;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Asistencia;

public sealed class ResolutorSitio(Gente360DbContext db, IAsignacionSitioRepositorio asignaciones) : IResolutorSitio
{
    public async Task<SitioTrabajo?> SitioEfectivoAsync(long inst, long personaId, long? unidadId, DateOnly fecha, CancellationToken ct = default)
    {
        var a = await asignaciones.VigentePorPersonaAsync(inst, personaId, fecha, ct);
        if (a is null && unidadId is { } u) a = await asignaciones.VigentePorUnidadAsync(inst, u, fecha, ct);
        if (a is null) return null;
        return await db.SitiosTrabajo.AsNoTracking().FirstOrDefaultAsync(s => s.InstitucionId == inst && s.Id == a.SitioTrabajoId && s.Activo, ct);
    }
}
