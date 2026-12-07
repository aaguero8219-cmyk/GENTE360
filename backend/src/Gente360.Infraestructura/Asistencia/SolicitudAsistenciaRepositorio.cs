using Gente360.Dominio.Asistencia;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Asistencia;

public sealed class SolicitudAsistenciaRepositorio(Gente360DbContext db) : ISolicitudAsistenciaRepositorio
{
    public async Task<SolicitudAsistencia> CrearAsync(long inst, SolicitudAsistencia solicitud, CancellationToken ct = default)
    {
        solicitud.InstitucionId = inst;
        db.SolicitudesAsistencia.Add(solicitud);
        await db.SaveChangesAsync(ct);
        return solicitud;
    }

    public Task<SolicitudAsistencia?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.SolicitudesAsistencia.FirstOrDefaultAsync(s => s.InstitucionId == inst && s.Id == id, ct);

    public Task GuardarAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);

    public async Task<IReadOnlyList<SolicitudAsistencia>> DePersonaAsync(long inst, long personaId, CancellationToken ct = default) =>
        await db.SolicitudesAsistencia.AsNoTracking()
            .Where(s => s.InstitucionId == inst && s.PersonaId == personaId)
            .OrderByDescending(s => s.Fecha).ThenByDescending(s => s.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<SolicitudAsistencia>> PorEstadoAsync(long inst, EstadoSolicitudAsistencia estado, CancellationToken ct = default) =>
        await db.SolicitudesAsistencia.AsNoTracking()
            .Where(s => s.InstitucionId == inst && s.Estado == estado)
            .OrderBy(s => s.Fecha).ThenBy(s => s.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<SolicitudAsistencia>> AprobadasDelDiaAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default) =>
        await db.SolicitudesAsistencia.AsNoTracking()
            .Where(s => s.InstitucionId == inst && s.PersonaId == personaId && s.Fecha == fecha
                        && s.Estado == EstadoSolicitudAsistencia.Aprobada)
            .OrderBy(s => s.Id).ToListAsync(ct);
}
