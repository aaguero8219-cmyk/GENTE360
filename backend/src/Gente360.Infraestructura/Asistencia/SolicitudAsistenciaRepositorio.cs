using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Asistencia;

public sealed class SolicitudAsistenciaRepositorio(Gente360DbContext db) : ISolicitudAsistenciaRepositorio
{
    public async Task<SolicitudAsistencia> CrearAsync(long inst, SolicitudAsistencia solicitud, long? actorId = null, CancellationToken ct = default)
    {
        solicitud.InstitucionId = inst;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SolicitudesAsistencia.Add(solicitud);
        await db.SaveChangesAsync(ct);
        if (actorId is not null)
        {
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = inst,
                UsuarioId = actorId,
                Accion = "asistencia_solicitud_creada",
                Entidad = nameof(SolicitudAsistencia).ToLowerInvariant(),
                EntidadId = solicitud.Id.ToString(CultureInfo.InvariantCulture),
                ValorNuevo = JsonSerializer.Serialize(new
                {
                    personaId = solicitud.PersonaId, tipo = solicitud.Tipo.ToString(), fecha = solicitud.Fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                }),
                Fecha = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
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
