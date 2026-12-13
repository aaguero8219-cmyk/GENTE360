using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Vacaciones;

public sealed class SolicitudVacacionesRepositorio(Gente360DbContext db) : ISolicitudVacacionesRepositorio
{
    public async Task<long> CrearAsync(SolicitudVacaciones s, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SolicitudesVacaciones.Add(s);
        await db.SaveChangesAsync(ct);
        Registrar(s, "solicitud_vacaciones_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return s.Id;
    }

    public Task<SolicitudVacaciones?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.SolicitudesVacaciones.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<IReadOnlyList<SolicitudVacaciones>> ListarPorPersonaAsync(long inst, long personaId, CancellationToken ct = default) =>
        await db.SolicitudesVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId)
            .OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public async Task ActualizarEstadoAsync(SolicitudVacaciones s, string accion, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        Registrar(s, accion, usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<bool> SolapaAsync(long inst, long personaId, DateOnly desde, DateOnly hasta, long? excluyendoId, CancellationToken ct = default) =>
        db.SolicitudesVacaciones.AsNoTracking().AnyAsync(x => x.InstitucionId == inst && x.PersonaId == personaId
            && (x.Estado == EstadoSolicitud.Solicitada || x.Estado == EstadoSolicitud.Aprobada)
            && x.FechaDesde <= hasta && x.FechaHasta >= desde
            && (excluyendoId == null || x.Id != excluyendoId), ct);

    public async Task<decimal> ReservadoAsync(long inst, long personaId, CancellationToken ct = default) =>
        await db.SolicitudesVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId
                && (x.Estado == EstadoSolicitud.Solicitada || x.Estado == EstadoSolicitud.Aprobada))
            .SumAsync(x => (decimal?)x.DiasHabiles, ct) ?? 0m;

    public async Task<(IReadOnlyList<ItemBandejaVac> Items, int Total)> BandejaAsync(
        long inst, IReadOnlyCollection<long> unidadesDesignadas, AlcanceVisible? alcanceCentral, int pagina, int tamano, CancellationToken ct = default)
    {
        var designadas = unidadesDesignadas.ToList();
        var centralTotal = alcanceCentral is { EsTotal: true };
        var central = alcanceCentral is { EsTotal: false } ? alcanceCentral.UnidadIds!.ToList() : [];
        if (!centralTotal && designadas.Count == 0 && central.Count == 0) return ([], 0);

        var consulta = from s in db.SolicitudesVacaciones.AsNoTracking()
                       join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
                       where s.InstitucionId == inst && p.InstitucionId == inst && s.Estado == EstadoSolicitud.Solicitada
                             && (centralTotal
                                 || (p.UnidadId != null && designadas.Contains(p.UnidadId.Value))
                                 || (p.UnidadId != null && central.Contains(p.UnidadId.Value)))
                       orderby s.FechaCreacion, s.Id
                       select new Fila(s.Id, s.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.UnidadId,
                           s.FechaDesde, s.FechaHasta, s.DiasHabiles, s.FechaCreacion);
        var total = await consulta.CountAsync(ct);
        var filas = await consulta.Skip((Math.Max(pagina, 1) - 1) * tamano).Take(tamano).ToListAsync(ct);
        var items = filas.Select(f => new ItemBandejaVac(f.Id, f.PersonaId,
            string.Join(' ', new[] { f.Nombre, f.PrimerApellido, f.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))),
            f.UnidadId, f.FechaDesde, f.FechaHasta, f.DiasHabiles, f.FechaCreacion)).ToList();
        return (items, total);
    }

    private sealed record Fila(long Id, long PersonaId, string Nombre, string PrimerApellido, string? SegundoApellido,
        long? UnidadId, DateOnly FechaDesde, DateOnly FechaHasta, decimal DiasHabiles, DateTimeOffset FechaCreacion);

    private void Registrar(SolicitudVacaciones s, string accion, long usuarioId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = s.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(SolicitudVacaciones).ToLowerInvariant(),
        EntidadId = s.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new { personaId = s.PersonaId, estado = s.Estado.ToString(), desde = s.FechaDesde, hasta = s.FechaHasta, dias = s.DiasHabiles }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
