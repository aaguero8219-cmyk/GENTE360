using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Vacaciones;

public sealed class ProcesoColectivoRepositorio(Gente360DbContext db) : IProcesoColectivoRepositorio
{
    public async Task<long> CrearAsync(ProcesoColectivoVacaciones p, IReadOnlyList<long> personaIds, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var t in p.Tramos) t.InstitucionId = p.InstitucionId;
        foreach (var id in personaIds) p.Participantes.Add(new ParticipanteProcesoColectivo { InstitucionId = p.InstitucionId, PersonaId = id });
        db.ProcesosColectivosVacaciones.Add(p);
        await db.SaveChangesAsync(ct);
        Registrar(p, "vacaciones_colectiva_generada", usuarioId, new { participantes = personaIds.Count, tramos = p.Tramos.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return p.Id;
    }

    public Task<ProcesoColectivoVacaciones?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.ProcesosColectivosVacaciones.Include(x => x.Tramos).Include(x => x.Participantes)
            .AsSplitQuery().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<IReadOnlyList<ProcesoColectivoVacaciones>> ListarAsync(long inst, CancellationToken ct = default) =>
        await db.ProcesosColectivosVacaciones.AsNoTracking().Include(x => x.Tramos).Include(x => x.Participantes).AsSplitQuery()
            .Where(x => x.InstitucionId == inst).OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public async Task<bool> ReclamarSolicitadoAsync(long inst, long id, CancellationToken ct = default) =>
        await db.ProcesosColectivosVacaciones.Where(x => x.InstitucionId == inst && x.Id == id && x.Estado == EstadoProcesoColectivo.Borrador)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoProcesoColectivo.Solicitado), ct) == 1;

    public async Task LiberarBorradorAsync(long inst, long id, CancellationToken ct = default) =>
        await db.ProcesosColectivosVacaciones.Where(x => x.InstitucionId == inst && x.Id == id && x.Estado == EstadoProcesoColectivo.Solicitado)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoProcesoColectivo.Borrador), ct);

    public async Task GuardarSolicitudAsync(ProcesoColectivoVacaciones p, int generadas, int excluidos, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        Registrar(p, "vacaciones_colectiva_solicitada", usuarioId, new { generadas, excluidos });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<SolicitudVacaciones>> BoletasAsync(long inst, long procesoId, CancellationToken ct = default) =>
        await db.SolicitudesVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.ProcesoColectivoId == procesoId).OrderBy(x => x.PersonaId).ThenBy(x => x.Id).ToListAsync(ct);

    public async Task<bool> ResolverEnBloqueAsync(long inst, long id, bool aprobar, string? observacion, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var nuevo = aprobar ? EstadoProcesoColectivo.Aprobado : EstadoProcesoColectivo.Rechazado;
        var ahora = DateTimeOffset.UtcNow;
        var tomado = await db.ProcesosColectivosVacaciones.Where(x => x.InstitucionId == inst && x.Id == id && x.Estado == EstadoProcesoColectivo.Solicitado)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, nuevo).SetProperty(x => x.AprobadoPor, (long?)usuarioId)
                .SetProperty(x => x.FechaResolucion, (DateTimeOffset?)ahora).SetProperty(x => x.Observacion, observacion), ct);
        if (tomado != 1) return false;

        var boletas = await db.SolicitudesVacaciones
            .Where(x => x.InstitucionId == inst && x.ProcesoColectivoId == id && x.Estado == EstadoSolicitud.Solicitada).ToListAsync(ct);
        var ids = boletas.Select(b => b.Id).ToList();
        if (!aprobar && ids.Count > 0)
        {
            var movs = await db.MovimientosVacaciones.Where(m => m.InstitucionId == inst && ids.Contains(m.SolicitudId) && !m.Anulado).ToListAsync(ct);
            foreach (var m in movs) m.Anulado = true;
        }
        foreach (var b in boletas)
        {
            b.Estado = aprobar ? EstadoSolicitud.Aprobada : EstadoSolicitud.Rechazada;
            b.AprobadoPor = usuarioId;
            b.FechaResolucion = ahora;
            if (!aprobar) b.Observacion = observacion;
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = inst, UsuarioId = usuarioId, Accion = aprobar ? "vacaciones_solicitud_aprobada" : "vacaciones_solicitud_rechazada",
                Entidad = nameof(SolicitudVacaciones).ToLowerInvariant(), EntidadId = b.Id.ToString(CultureInfo.InvariantCulture),
                ValorNuevo = JsonSerializer.Serialize(new { personaId = b.PersonaId, estado = b.Estado.ToString(), procesoColectivoId = id }), Fecha = ahora,
            });
        }
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst, UsuarioId = usuarioId, Accion = aprobar ? "vacaciones_colectiva_aprobada" : "vacaciones_colectiva_rechazada",
            Entidad = "proceso_colectivo_vacaciones", EntidadId = id.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = JsonSerializer.Serialize(new { estado = nuevo.ToString(), boletas = boletas.Count }), Fecha = ahora,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (db.ChangeTracker.Entries<ProcesoColectivoVacaciones>().FirstOrDefault(e => e.Entity.Id == id) is { } seguido) await seguido.ReloadAsync(ct);
        return true;
    }

    private void Registrar(ProcesoColectivoVacaciones p, string accion, long usuarioId, object detalle) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = p.InstitucionId, UsuarioId = usuarioId, Accion = accion, Entidad = "proceso_colectivo_vacaciones",
        EntidadId = p.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new { nombre = p.Nombre, estado = p.Estado.ToString(), detalle }), Fecha = DateTimeOffset.UtcNow,
    });
}
