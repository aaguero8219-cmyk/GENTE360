using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente.Actualizaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Expediente;

public sealed class SolicitudActualizacionRepositorio(Gente360DbContext db) : ISolicitudActualizacionRepositorio
{
    public async Task CrearAsync(SolicitudActualizacionDatos s, long actorId, CancellationToken ct = default)
    {
        // El endpoint evita la segunda pendiente con HayPendienteAsync; el indice parcial
        // ux_actualizacion_pendiente es la red de seguridad (un 23505 sale como el error normal).
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SolicitudesActualizacionDatos.Add(s);
        await db.SaveChangesAsync(ct);
        Registrar(s, "actualizacion_solicitada", actorId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<SolicitudActualizacionDatos>> ListarDePersonaAsync(long inst, long personaId, CancellationToken ct = default) =>
        await db.SolicitudesActualizacionDatos.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId)
            .OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public Task<SolicitudActualizacionDatos?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.SolicitudesActualizacionDatos.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public Task<bool> HayPendienteAsync(long inst, long personaId, CancellationToken ct = default) =>
        db.SolicitudesActualizacionDatos.AsNoTracking()
            .AnyAsync(x => x.InstitucionId == inst && x.PersonaId == personaId
                && x.Estado == EstadoSolicitudActualizacion.Solicitada, ct);

    public async Task<(IReadOnlyList<SolicitudActualizacionDatos> Items, int Total)> BandejaAsync(
        long inst, AlcanceVisible central, int pagina, int tamano, CancellationToken ct = default)
    {
        // Alcance TOTAL (null) = toda la institucion; un conjunto = solo esas unidades; vacio = nadie (falla cerrada).
        var centralTotal = central.EsTotal;
        var unidades = central.EsTotal ? [] : central.UnidadIds!.ToList();
        if (!centralTotal && unidades.Count == 0) return ([], 0);

        var consulta = from s in db.SolicitudesActualizacionDatos.AsNoTracking()
                       join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
                       where s.InstitucionId == inst && p.InstitucionId == inst
                             && s.Estado == EstadoSolicitudActualizacion.Solicitada
                             && (centralTotal || (p.UnidadId != null && unidades.Contains(p.UnidadId.Value)))
                       orderby s.FechaCreacion, s.Id
                       select s;
        var total = await consulta.CountAsync(ct);
        var items = await consulta.Skip((Math.Max(pagina, 1) - 1) * tamano).Take(tamano).ToListAsync(ct);
        return (items, total);
    }

    public async Task ResolverAsync(SolicitudActualizacionDatos s, string accion, long actorId, CancellationToken ct = default)
    {
        // El llamador ya fijo el Estado (Aprobada/Rechazada/Cancelada) y el motivo; aqui se sellan resuelto_por/fecha.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        s.ResueltoPor = actorId;
        s.FechaResolucion = DateTimeOffset.UtcNow;
        if (db.Entry(s).State == EntityState.Detached) db.SolicitudesActualizacionDatos.Update(s);
        await db.SaveChangesAsync(ct);
        Registrar(s, accion, actorId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Registrar(SolicitudActualizacionDatos s, string accion, long actorId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = s.InstitucionId,
        UsuarioId = actorId,
        Accion = accion,
        Entidad = nameof(SolicitudActualizacionDatos).ToLowerInvariant(),
        EntidadId = s.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new
        {
            personaId = s.PersonaId, estado = s.Estado.ToString(),
            resueltoPor = s.ResueltoPor, motivo = s.MotivoResolucion,
        }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
