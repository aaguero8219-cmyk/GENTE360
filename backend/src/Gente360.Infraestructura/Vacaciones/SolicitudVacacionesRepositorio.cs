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

    public async Task<long> CrearConDiasAsync(SolicitudVacaciones s, IReadOnlyList<DiaVacaciones> dias, IReadOnlyList<MovimientoVacaciones> movimientos, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SolicitudesVacaciones.Add(s);
        await db.SaveChangesAsync(ct);
        foreach (var d in dias) { d.SolicitudId = s.Id; d.InstitucionId = s.InstitucionId; }
        foreach (var m in movimientos) { m.SolicitudId = s.Id; m.InstitucionId = s.InstitucionId; }
        db.DiasVacaciones.AddRange(dias);
        db.MovimientosVacaciones.AddRange(movimientos);
        Registrar(s, "solicitud_vacaciones_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return s.Id;
    }

    public async Task<IReadOnlyList<DiaVacaciones>> DiasDeAsync(long inst, long solicitudId, CancellationToken ct = default) =>
        await db.DiasVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitudId == solicitudId)
            .OrderBy(x => x.Fecha).ThenBy(x => x.Id).ToListAsync(ct);

    public async Task AnularMovimientosAsync(long inst, long solicitudId, string accion, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var movs = await db.MovimientosVacaciones
            .Where(x => x.InstitucionId == inst && x.SolicitudId == solicitudId && !x.Anulado).ToListAsync(ct);
        foreach (var m in movs) m.Anulado = true;
        var s = await db.SolicitudesVacaciones.FirstAsync(x => x.InstitucionId == inst && x.Id == solicitudId, ct);
        await db.SaveChangesAsync(ct);
        Registrar(s, accion, usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<decimal> ReintegradoPorDiaAsync(long inst, long madreId, DateOnly fecha, CancellationToken ct = default) =>
        await (from d in db.DiasVacaciones.AsNoTracking()
               join s in db.SolicitudesVacaciones.AsNoTracking() on d.SolicitudId equals s.Id
               where d.InstitucionId == inst && s.InstitucionId == inst && s.Tipo == TipoBoleta.Hija && s.BoletaMadreId == madreId
                     && d.Fecha == fecha && (s.Estado == EstadoSolicitud.Solicitada || s.Estado == EstadoSolicitud.Aprobada)
               select (decimal?)d.Fraccion).SumAsync(ct) ?? 0m;

    public async Task AprobarReintegroAsync(SolicitudVacaciones hija, string accion, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ya = await db.MovimientosVacaciones.AnyAsync(x => x.InstitucionId == hija.InstitucionId && x.SolicitudId == hija.Id && !x.Anulado, ct);
        if (!ya)
        {
            var porPeriodo = await db.DiasVacaciones.AsNoTracking()
                .Where(x => x.InstitucionId == hija.InstitucionId && x.SolicitudId == hija.Id).ToListAsync(ct);
            var ahora = DateTimeOffset.UtcNow;
            db.MovimientosVacaciones.AddRange(porPeriodo.GroupBy(x => x.PeriodoId).Select(g => new MovimientoVacaciones
            {
                InstitucionId = hija.InstitucionId, PeriodoId = g.Key, SolicitudId = hija.Id, Tipo = TipoMovimiento.Reintegro,
                Dias = g.Sum(x => x.Fraccion), Fecha = ahora, CreadoPor = usuarioId,
            }));
        }
        await db.SaveChangesAsync(ct);
        Registrar(hija, accion, usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<bool> SolapaAsync(long inst, long personaId, DateOnly desde, DateOnly hasta, long? excluyendoId, CancellationToken ct = default) =>
        db.SolicitudesVacaciones.AsNoTracking().AnyAsync(x => x.InstitucionId == inst && x.PersonaId == personaId
            && (x.Estado == EstadoSolicitud.Solicitada || x.Estado == EstadoSolicitud.Aprobada)
            && x.FechaDesde <= hasta && x.FechaHasta >= desde
            && (excluyendoId == null || x.Id != excluyendoId), ct);

    public async Task<bool> SolapaDiasAsync(long inst, long personaId, IReadOnlyCollection<DateOnly> fechas, CancellationToken ct = default)
    {
        if (fechas.Count == 0) return false;
        var lista = fechas.ToList();
        var desde = lista.Min();
        var hasta = lista.Max();
        var vigentes = db.SolicitudesVacaciones.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == personaId && x.Tipo == TipoBoleta.Madre
            && (x.Estado == EstadoSolicitud.Solicitada || x.Estado == EstadoSolicitud.Aprobada));
        var conDias = await (from d in db.DiasVacaciones.AsNoTracking()
                             join s in vigentes on d.SolicitudId equals s.Id
                             where d.InstitucionId == inst && lista.Contains(d.Fecha)
                             select d.Id).AnyAsync(ct);
        if (conDias) return true;
        // Solicitudes antiguas (sin filas de dias): se comparan por rango.
        return await vigentes.AnyAsync(s => s.FechaDesde <= hasta && s.FechaHasta >= desde
            && !db.DiasVacaciones.Any(d => d.InstitucionId == inst && d.SolicitudId == s.Id), ct);
    }

    public async Task<IReadOnlyDictionary<long, IReadOnlyList<DiaVacaciones>>> DiasDeVariasAsync(long inst, IReadOnlyCollection<long> solicitudIds, CancellationToken ct = default)
    {
        if (solicitudIds.Count == 0) return new Dictionary<long, IReadOnlyList<DiaVacaciones>>();
        var ids = solicitudIds.ToList();
        var filas = await db.DiasVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && ids.Contains(x.SolicitudId))
            .OrderBy(x => x.Fecha).ThenBy(x => x.Id).ToListAsync(ct);
        return filas.GroupBy(x => x.SolicitudId).ToDictionary(g => g.Key, g => (IReadOnlyList<DiaVacaciones>)g.ToList());
    }

    public async Task<decimal> ReservadoAsync(long inst, long personaId, CancellationToken ct = default) =>
        await db.SolicitudesVacaciones.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId && x.Tipo == TipoBoleta.Madre
                && (x.Estado == EstadoSolicitud.Solicitada || x.Estado == EstadoSolicitud.Aprobada)
                && !db.MovimientosVacaciones.Any(m => m.InstitucionId == inst && m.SolicitudId == x.Id
                    && m.Tipo == TipoMovimiento.Consumo && !m.Anulado))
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
                       where s.InstitucionId == inst && p.InstitucionId == inst && s.Estado == EstadoSolicitud.Solicitada && s.ProcesoColectivoId == null
                             && (centralTotal
                                 || (p.UnidadId != null && designadas.Contains(p.UnidadId.Value))
                                 || (p.UnidadId != null && central.Contains(p.UnidadId.Value)))
                       orderby s.FechaCreacion, s.Id
                       select new Fila(s.Id, s.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.UnidadId,
                           s.FechaDesde, s.FechaHasta, s.DiasHabiles, s.FechaCreacion, s.Tipo, s.BoletaMadreId);
        var total = await consulta.CountAsync(ct);
        var filas = await consulta.Skip((Math.Max(pagina, 1) - 1) * tamano).Take(tamano).ToListAsync(ct);
        var items = filas.Select(f => new ItemBandejaVac(f.Id, f.PersonaId,
            string.Join(' ', new[] { f.Nombre, f.PrimerApellido, f.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))),
            f.UnidadId, f.FechaDesde, f.FechaHasta, f.DiasHabiles, f.FechaCreacion, f.Tipo, f.BoletaMadreId)).ToList();
        return (items, total);
    }

    private sealed record Fila(long Id, long PersonaId, string Nombre, string PrimerApellido, string? SegundoApellido,
        long? UnidadId, DateOnly FechaDesde, DateOnly FechaHasta, decimal DiasHabiles, DateTimeOffset FechaCreacion, TipoBoleta Tipo, long? BoletaMadreId);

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
