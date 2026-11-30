using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Permisos;

public sealed class SolicitudPermisoRepositorio(Gente360DbContext db) : ISolicitudPermisoRepositorio
{
    public async Task<long> CrearAsync(SolicitudPermiso s, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SolicitudesPermiso.Add(s);
        await db.SaveChangesAsync(ct);
        Registrar(s, "solicitud_permiso_alta", usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return s.Id;
    }

    public Task<SolicitudPermiso?> ObtenerAsync(long inst, long id, CancellationToken ct = default) =>
        db.SolicitudesPermiso.FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);

    public async Task<IReadOnlyList<SolicitudPermiso>> ListarDePersonaAsync(long inst, long personaId, CancellationToken ct = default) =>
        await db.SolicitudesPermiso.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId)
            .OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public async Task ActualizarAsync(SolicitudPermiso s, string accion, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (db.Entry(s).State == EntityState.Detached) db.SolicitudesPermiso.Update(s);
        await db.SaveChangesAsync(ct);
        Registrar(s, accion, usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ResolverAsync(SolicitudPermiso s, string accion, long usuarioId, PeriodoNoComputable? periodoACrear,
        bool eliminarPeriodoLigado, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (periodoACrear is not null)
        {
            db.PeriodosNoComputables.Add(periodoACrear);
            await db.SaveChangesAsync(ct);
            s.PeriodoNoComputableId = periodoACrear.Id;
        }
        else if (eliminarPeriodoLigado && s.PeriodoNoComputableId is { } pid)
        {
            var periodo = await db.PeriodosNoComputables.FirstOrDefaultAsync(p => p.InstitucionId == s.InstitucionId && p.Id == pid, ct);
            if (periodo is not null) db.PeriodosNoComputables.Remove(periodo);
            s.PeriodoNoComputableId = null;
        }
        if (db.Entry(s).State == EntityState.Detached) db.SolicitudesPermiso.Update(s);
        await db.SaveChangesAsync(ct);
        Registrar(s, accion, usuarioId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<bool> SolapaAsync(long inst, long personaId, DateOnly desde, DateOnly hasta,
        TimeOnly? horaInicio, TimeOnly? horaFin, long? excluirId, CancellationToken ct = default)
    {
        var conHoras = horaInicio is not null && horaFin is not null;
        var hi = horaInicio ?? TimeOnly.MinValue;
        var hf = horaFin ?? TimeOnly.MaxValue;
        // Inicio/fin efectivos: dias -> FechaDesde/FechaHasta; horas -> Fecha. Si ambos lados son por horas y el
        // dia coincide, ademas deben traslaparse los horarios; en cualquier otro caso basta el traslape de fechas.
        return db.SolicitudesPermiso.AsNoTracking().AnyAsync(x => x.InstitucionId == inst && x.PersonaId == personaId
            && (x.Estado == EstadoSolicitudPermiso.Solicitada || x.Estado == EstadoSolicitudPermiso.Aprobada)
            && (x.FechaDesde ?? x.Fecha) <= hasta && (x.FechaHasta ?? x.Fecha) >= desde
            && (!conHoras || x.HoraInicio == null || x.HoraFin == null || (x.HoraInicio < hf && x.HoraFin > hi))
            && (excluirId == null || x.Id != excluirId), ct);
    }

    public async Task<decimal> ConsumoAnualAsync(long inst, long personaId, long tipoId, int anio, CancellationToken ct = default)
    {
        var ini = new DateOnly(anio, 1, 1);
        var fin = new DateOnly(anio, 12, 31);
        return await db.SolicitudesPermiso.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId && x.TipoPermisoId == tipoId
                && (x.Estado == EstadoSolicitudPermiso.Solicitada || x.Estado == EstadoSolicitudPermiso.Aprobada)
                && (x.FechaDesde ?? x.Fecha) >= ini && (x.FechaDesde ?? x.Fecha) <= fin)
            .SumAsync(x => (decimal?)x.Cantidad, ct) ?? 0m;
    }

    public async Task<(IReadOnlyList<ItemBandejaPermiso> Items, int Total)> BandejaAsync(
        long inst, IReadOnlyCollection<long> unidadesDesignadas, AlcanceVisible? alcanceCentral, int pagina, int tamano, CancellationToken ct = default)
    {
        var designadas = unidadesDesignadas.ToList();
        var centralTotal = alcanceCentral is { EsTotal: true };
        var central = alcanceCentral is { EsTotal: false } ? alcanceCentral.UnidadIds!.ToList() : [];
        if (!centralTotal && designadas.Count == 0 && central.Count == 0) return ([], 0);

        var consulta = from s in db.SolicitudesPermiso.AsNoTracking()
                       join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
                       join t in db.TiposPermiso.AsNoTracking() on s.TipoPermisoId equals t.Id
                       where s.InstitucionId == inst && p.InstitucionId == inst && t.InstitucionId == inst
                             && s.Estado == EstadoSolicitudPermiso.Solicitada
                             && (centralTotal
                                 || (p.UnidadId != null && designadas.Contains(p.UnidadId.Value))
                                 || (p.UnidadId != null && central.Contains(p.UnidadId.Value)))
                       orderby s.FechaCreacion, s.Id
                       select new Fila(s.Id, s.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.UnidadId,
                           s.TipoPermisoId, t.Nombre, t.UnidadMedida, s.FechaDesde, s.FechaHasta, s.Fecha, s.Cantidad, s.FechaCreacion);
        var total = await consulta.CountAsync(ct);
        var filas = await consulta.Skip((Math.Max(pagina, 1) - 1) * tamano).Take(tamano).ToListAsync(ct);
        var items = filas.Select(f => new ItemBandejaPermiso(f.Id, f.PersonaId,
            string.Join(' ', new[] { f.Nombre, f.PrimerApellido, f.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))),
            f.UnidadId, f.TipoId, f.TipoNombre, f.Unidad,
            f.Unidad == UnidadMedidaPermiso.Horas ? (f.Fecha ?? default) : (f.FechaDesde ?? f.Fecha ?? default),
            f.Unidad == UnidadMedidaPermiso.Horas ? null : f.FechaHasta,
            f.Cantidad, f.FechaCreacion)).ToList();
        return (items, total);
    }

    private sealed record Fila(long Id, long PersonaId, string Nombre, string PrimerApellido, string? SegundoApellido,
        long? UnidadId, long TipoId, string TipoNombre, UnidadMedidaPermiso Unidad, DateOnly? FechaDesde, DateOnly? FechaHasta,
        DateOnly? Fecha, decimal Cantidad, DateTimeOffset FechaCreacion);

    private void Registrar(SolicitudPermiso s, string accion, long usuarioId) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = s.InstitucionId,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(SolicitudPermiso).ToLowerInvariant(),
        EntidadId = s.Id.ToString(CultureInfo.InvariantCulture),
        ValorNuevo = JsonSerializer.Serialize(new
        {
            personaId = s.PersonaId, tipoPermisoId = s.TipoPermisoId, estado = s.Estado.ToString(),
            desde = s.FechaDesde, hasta = s.FechaHasta, fecha = s.Fecha, horaInicio = s.HoraInicio, horaFin = s.HoraFin, cantidad = s.Cantidad,
        }),
        Fecha = DateTimeOffset.UtcNow,
    });
}
