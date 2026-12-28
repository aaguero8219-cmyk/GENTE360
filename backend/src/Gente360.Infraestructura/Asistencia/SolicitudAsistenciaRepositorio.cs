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

    public async Task<IReadOnlyList<(SolicitudAsistencia Solicitud, long? UnidadId, string PersonaNombre)>> BandejaAsync(long inst, EstadoSolicitudAsistencia? estado, CancellationToken ct = default)
    {
        var q = db.SolicitudesAsistencia.AsNoTracking().Where(s => s.InstitucionId == inst);
        if (estado is { } e) q = q.Where(s => s.Estado == e);
        var filas = await q
            .Join(db.Personas.Where(p => p.InstitucionId == inst), s => s.PersonaId, p => p.Id, (s, p) => new { s, p.UnidadId, p.Nombre, p.PrimerApellido, p.SegundoApellido })
            .OrderBy(x => x.s.Fecha).ThenBy(x => x.s.Id)
            .ToListAsync(ct);
        return filas.Select(x => (x.s, x.UnidadId,
            string.Join(' ', new[] { x.Nombre, x.PrimerApellido, x.SegundoApellido }.Where(n => !string.IsNullOrWhiteSpace(n))))).ToList();
    }

    public async Task ResolverAsync(long inst, SolicitudAsistencia solicitud, bool aprobar, long actorId, string? motivo, CancellationToken ct = default)
    {
        if (solicitud.InstitucionId != inst) throw new InvalidOperationException("La solicitud no pertenece a la instituci\u00f3n.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        solicitud.Estado = aprobar ? EstadoSolicitudAsistencia.Aprobada : EstadoSolicitudAsistencia.Rechazada;
        solicitud.ResueltoPor = actorId.ToString(CultureInfo.InvariantCulture);
        solicitud.FechaResolucion = DateTimeOffset.UtcNow;
        solicitud.MotivoResolucion = motivo;
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst,
            UsuarioId = actorId,
            Accion = aprobar ? "asistencia_solicitud_aprobada" : "asistencia_solicitud_rechazada",
            Entidad = nameof(SolicitudAsistencia).ToLowerInvariant(),
            EntidadId = solicitud.Id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = JsonSerializer.Serialize(new { personaId = solicitud.PersonaId, estado = solicitud.Estado.ToString() }),
            Fecha = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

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
