using Gente360.Dominio.Expediente.Anualidades;
using Gente360.Dominio.Reportes;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Reportes;

/// <summary>
/// Historial de movimientos de una persona, compuesto desde los modulos que ya los registran (sin tabla propia).
/// Toda consulta filtra por institucion ademas de la RLS. No lee diagnosticos, justificaciones ni montos.
/// </summary>
public sealed class HistorialMovimientosConsulta(Gente360DbContext db) : IHistorialMovimientosConsulta
{
    public async Task<HistorialMovimientos?> ObtenerAsync(long inst, long personaId, IReadOnlySet<TipoMovimientoPersona> visibles,
        IReadOnlySet<TipoMovimientoPersona> tipos, DateOnly? desde, DateOnly? hasta, DateOnly corte, CancellationToken ct = default)
    {
        var p = await db.Personas.AsNoTracking().Where(x => x.InstitucionId == inst && x.Id == personaId)
            .Select(x => new { x.NumeroIdentificacion, x.Nombre, x.PrimerApellido, x.SegundoApellido, x.FechaIngreso }).FirstOrDefaultAsync(ct);
        if (p is null) return null;
        var institucion = await db.Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.Nombre).FirstOrDefaultAsync(ct) ?? "";

        var m = new List<MovimientoPersona>();
        if (visibles.Contains(TipoMovimientoPersona.Nombramiento)) await Nombramientos(m, inst, personaId, p.FechaIngreso, corte, ct);
        if (visibles.Contains(TipoMovimientoPersona.AccionPersonal)) await Acciones(m, inst, personaId, ct);
        if (visibles.Contains(TipoMovimientoPersona.Cese)) await Ceses(m, inst, personaId, ct);
        if (visibles.Contains(TipoMovimientoPersona.Vacaciones)) await Vacaciones(m, inst, personaId, ct);
        if (visibles.Contains(TipoMovimientoPersona.Permiso)) await Permisos(m, inst, personaId, ct);
        if (visibles.Contains(TipoMovimientoPersona.Incapacidad)) await Incapacidades(m, inst, personaId, ct);
        if (visibles.Contains(TipoMovimientoPersona.HorasExtra)) await HorasExtra(m, inst, personaId, ct);
        if (visibles.Contains(TipoMovimientoPersona.Atestado)) await Atestados(m, inst, personaId, ct);
        if (visibles.Contains(TipoMovimientoPersona.Carrera)) await Carrera(m, inst, personaId, ct);
        if (visibles.Contains(TipoMovimientoPersona.Anualidad)) await Anualidades(m, inst, personaId, ct);
        if (visibles.Contains(TipoMovimientoPersona.ActualizacionDatos)) await Actualizaciones(m, inst, personaId, ct);

        var enRango = m.Where(x => (desde is null || x.Fecha >= desde) && (hasta is null || x.Fecha <= hasta)).ToList();
        var conteos = Enum.GetValues<TipoMovimientoPersona>().Where(visibles.Contains)
            .Select(t => new ConteoMovimiento(t, TextoMovimiento.De(t), enRango.Count(x => x.Tipo == t))).ToList();
        var lista = enRango.Where(x => tipos.Count == 0 || tipos.Contains(x.Tipo))
            .Select(x => x with { Estado = TextoMovimiento.Estado(x.Estado) })
            .OrderByDescending(x => x.Fecha).ThenBy(x => x.Tipo).ToList();
        var nombre = string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new HistorialMovimientos(institucion, p.NumeroIdentificacion, nombre, corte, desde, hasta, conteos, lista);
    }

    /// <summary>Fecha de un instante en hora de Costa Rica (UTC-6).</summary>
    private static DateOnly FechaCR(DateTimeOffset f) => DateOnly.FromDateTime(f.ToOffset(TimeSpan.FromHours(-6)).DateTime);

    private async Task Nombramientos(List<MovimientoPersona> m, long inst, long id, DateOnly ingreso, DateOnly corte, CancellationToken ct)
    {
        m.Add(new(TipoMovimientoPersona.Nombramiento, ingreso, "Ingreso a la instituci\u00f3n", null, null, null, null, null, "Registrado", null));
        foreach (var n in await db.Nombramientos.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
        {
            var estado = n.VigenciaDesde > corte ? "Programado" : n.VigenciaHasta is { } h && h <= corte ? "Finalizado" : "Vigente";
            m.Add(new(TipoMovimientoPersona.Nombramiento, n.VigenciaDesde, $"Nombramiento: {n.Puesto}", $"{n.Clase} \u00b7 {(n.Condicion == Dominio.Expediente.Condicion.PlazoFijo ? "Plazo fijo" : n.Condicion.ToString())}",
                n.VigenciaDesde, n.VigenciaHasta, null, null, estado, n.NumeroAccionPersonal));
        }
    }

    private async Task Acciones(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        var tipos = await db.TiposAccionPersonal.AsNoTracking().Where(x => x.InstitucionId == inst).ToDictionaryAsync(x => x.Id, x => x.Nombre, ct);
        foreach (var a in await db.SolicitudesAccionPersonal.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
            m.Add(new(TipoMovimientoPersona.AccionPersonal, a.FechaEfectiva, tipos.GetValueOrDefault(a.TipoAccionPersonalId, "Acci\u00f3n de personal"),
                $"Destino: {a.Puesto}", a.FechaEfectiva, a.VigenciaHastaDestino, null, null, a.Estado.ToString(), a.NumeroAccionPersonal));
    }

    private async Task Ceses(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        foreach (var c in await db.Ceses.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
            m.Add(new(TipoMovimientoPersona.Cese, c.Fecha, "Cese", c.Motivo, c.Fecha, null, null, null, "Registrado", c.NumeroAccionPersonal));
    }

    private async Task Vacaciones(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        foreach (var v in await db.SolicitudesVacaciones.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
            m.Add(new(TipoMovimientoPersona.Vacaciones, v.FechaDesde, v.Tipo == TipoBoleta.Hija ? "Reintegro de vacaciones" : "Vacaciones",
                v.Tipo == TipoBoleta.Hija ? $"De la boleta {v.BoletaMadreId}" : v.ProcesoColectivoId is null ? null : "Vacaciones colectivas",
                v.FechaDesde, v.FechaHasta, v.DiasHabiles, "d\u00edas h\u00e1biles", v.Estado.ToString(), $"Boleta {v.Id}"));
    }

    private async Task Permisos(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        var tipos = await db.TiposPermiso.AsNoTracking().Where(x => x.InstitucionId == inst).ToDictionaryAsync(x => x.Id, ct);
        foreach (var s in await db.SolicitudesPermiso.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
        {
            var t = tipos.GetValueOrDefault(s.TipoPermisoId);
            var fecha = s.FechaDesde ?? s.Fecha ?? FechaCR(s.FechaCreacion);
            m.Add(new(TipoMovimientoPersona.Permiso, fecha, t?.Nombre ?? "Permiso", t is null ? null : t.ConGoce ? "Con goce de salario" : "Sin goce de salario",
                fecha, s.FechaHasta ?? s.Fecha, s.Cantidad, s.FechaDesde is null ? "horas" : "d\u00edas h\u00e1biles", s.Estado.ToString(), $"Solicitud {s.Id}"));
        }
    }

    private async Task Incapacidades(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        var tipos = await db.TiposIncapacidad.AsNoTracking().Where(x => x.InstitucionId == inst).ToDictionaryAsync(x => x.Id, ct);
        var filas = await db.Incapacidades.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id)
            .Select(x => new { x.TipoIncapacidadId, x.FechaInicio, x.FechaFin, x.Dias, x.Boleta, x.Estado, x.IncapacidadOrigenId }).ToListAsync(ct);
        foreach (var i in filas)
        {
            var t = tipos.GetValueOrDefault(i.TipoIncapacidadId);
            m.Add(new(TipoMovimientoPersona.Incapacidad, i.FechaInicio, t?.Nombre ?? "Incapacidad",
                string.Join(" \u00b7 ", new[] { t?.Emisora.ToString(), i.IncapacidadOrigenId is null ? null : "Pr\u00f3rroga" }.Where(x => x is not null)),
                i.FechaInicio, i.FechaFin, i.Dias, "d\u00edas naturales", i.Estado.ToString(), $"Boleta {i.Boleta}"));
        }
    }

    private async Task HorasExtra(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        var filas = await db.SolicitudesHoraExtra.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Estado, x.TotalHoras, x.FechaCreacion }).ToListAsync(ct);
        var ids = filas.Select(x => x.Id).ToList();
        var rangos = await db.DetallesHoraExtra.AsNoTracking().Where(d => d.InstitucionId == inst && ids.Contains(d.SolicitudId))
            .GroupBy(d => d.SolicitudId).Select(g => new { g.Key, Desde = g.Min(x => x.Fecha), Hasta = g.Max(x => x.Fecha) }).ToDictionaryAsync(x => x.Key, ct);
        foreach (var h in filas)
        {
            var r = rangos.GetValueOrDefault(h.Id);
            var desde = r?.Desde ?? FechaCR(h.FechaCreacion);
            m.Add(new(TipoMovimientoPersona.HorasExtra, desde, "Horas extra", null, desde, r?.Hasta, h.TotalHoras, "horas", h.Estado.ToString(), $"Solicitud {h.Id}"));
        }
    }

    private async Task Atestados(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        void Agregar(DateOnly fecha, string texto, string? detalle, DateOnly? desde, DateOnly? hasta, decimal? horas, object estado) =>
            m.Add(new(TipoMovimientoPersona.Atestado, fecha, texto, detalle, desde, hasta, horas, horas is null ? null : "horas", estado.ToString()!, null));

        foreach (var g in await db.GradosAcademicos.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
            Agregar(g.FechaObtencion, $"Grado acad\u00e9mico: {g.Titulo}", g.Carrera, null, null, null, g.EstadoVerificacion);
        foreach (var c in await db.Certificaciones.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
            Agregar(c.FechaEmision ?? FechaCR(c.FechaCreacion), $"Certificaci\u00f3n: {c.Nombre}", c.EntidadEmisora, c.FechaEmision, c.FechaVencimiento, null, c.EstadoVerificacion);
        foreach (var c in await db.Capacitaciones.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
            Agregar(c.FechaInicio, $"Capacitaci\u00f3n: {c.Nombre}", c.EntidadOrganizadora, c.FechaInicio, c.FechaFin, c.Horas, c.EstadoVerificacion);
        foreach (var x in await db.ExperienciasLaborales.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
            Agregar(x.FechaInicio, $"Experiencia: {x.Puesto}", x.Empleador, x.FechaInicio, x.FechaFin, null, x.EstadoVerificacion);
        foreach (var i in await db.Idiomas.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
            Agregar(FechaCR(i.FechaCreacion), $"Idioma: {i.Nombre}", null, null, null, null, i.EstadoVerificacion);
    }

    private async Task Carrera(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        foreach (var s in await db.Solicitudes.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id)
                     .Select(x => new { x.Id, x.Tipo, x.FechaRecibo, x.Estado }).ToListAsync(ct))
            m.Add(new(TipoMovimientoPersona.Carrera, FechaCR(s.FechaRecibo), "Solicitud de carrera profesional", s.Tipo.ToString(), null, null, null, null,
                s.Estado.ToString(), $"Solicitud {s.Id}"));
        foreach (var r in await db.Reconocimientos.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
            m.Add(new(TipoMovimientoPersona.Carrera, r.Rige, "Reconocimiento de puntos", r.NormaSustento, r.Rige, r.UltimoDiaPago, r.Puntos, "puntos",
                r.Estado.ToString(), r.SolicitudId is { } s ? $"Solicitud {s}" : null));
    }

    private async Task Anualidades(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        foreach (var r in await db.ReconocimientosAnualidad.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id).ToListAsync(ct))
        {
            var propia = r.Origen == OrigenAnualidad.Institucion;
            m.Add(new(TipoMovimientoPersona.Anualidad, r.Rige, propia ? "Anualidades de la instituci\u00f3n" : "Anualidades reconocidas de otra instituci\u00f3n",
                propia ? (r.Cantidad == 1 ? $"A\u00f1o de servicio {r.PrimerAnio}" : $"A\u00f1os de servicio {r.PrimerAnio} a {r.UltimoAnio}") : r.Entidad,
                r.Desde, r.Hasta, r.Cantidad, r.Cantidad == 1 ? "anualidad" : "anualidades", r.Estado.ToString(), r.Resolucion));
        }
    }

    private async Task Actualizaciones(List<MovimientoPersona> m, long inst, long id, CancellationToken ct)
    {
        // Solo el hecho: que datos cambiaron se consulta en su propia bandeja.
        foreach (var s in await db.SolicitudesActualizacionDatos.AsNoTracking().Where(x => x.InstitucionId == inst && x.PersonaId == id).OrderBy(x => x.Id)
                     .Select(x => new { x.Id, x.FechaCreacion, x.Estado }).ToListAsync(ct))
            m.Add(new(TipoMovimientoPersona.ActualizacionDatos, FechaCR(s.FechaCreacion), "Actualizaci\u00f3n de datos personales", null, null, null, null, null,
                s.Estado.ToString(), $"Solicitud {s.Id}"));
    }
}
