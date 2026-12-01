using System.Globalization;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Reportes;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Reportes;

/// <summary>
/// Consultas agregadas del modulo de reportes. REGLA: toda consulta filtra explicitamente por
/// <c>InstitucionId == inst</c> ademas de la RLS (doble barrera multi-institucion).
/// </summary>
public sealed class ReportesConsulta(Gente360DbContext db) : IReportesConsulta
{
    private const string SinUnidad = "(sin unidad)";

    // ---------------------------------------------------------------- Dotacion

    public async Task<DotacionReporte> DotacionAsync(long inst, DateOnly corte, CancellationToken ct = default)
    {
        var porEstado = await db.Personas.AsNoTracking()
            .Where(p => p.InstitucionId == inst)
            .GroupBy(p => p.Estado)
            .Select(g => new { Estado = g.Key, Cantidad = g.Count() })
            .ToListAsync(ct);
        int Total(EstadoPersona e) => porEstado.Where(x => x.Estado == e).Sum(x => x.Cantidad);

        var activasPorUnidad = await db.Personas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.Estado == EstadoPersona.Activo)
            .GroupBy(p => p.UnidadId)
            .Select(g => new { UnidadId = g.Key, Cantidad = g.Count() })
            .ToListAsync(ct);
        var unidades = await NombresUnidad(inst, ct);
        // Unidad nula o que no resuelve: se agrupan bajo "(sin unidad)" con UnidadId nulo.
        var porUnidad = activasPorUnidad
            .GroupBy(x => x.UnidadId is { } id && unidades.ContainsKey(id) ? x.UnidadId : null)
            .Select(g => new ConteoUnidad(g.Key, g.Key is { } id ? unidades[id] : SinUnidad, g.Sum(x => x.Cantidad)))
            .OrderBy(x => x.Unidad, StringComparer.CurrentCulture)
            .ToList();

        // Condicion del nombramiento vigente al corte: UNA sola query. Rango [desde, hasta) como en NombramientoRepositorio.
        // Las personas activas sin nombramiento vigente no cuentan en PorCondicion (decision documentada).
        var condiciones = await CondicionesVigentes(inst, corte, ct);
        var porCondicion = condiciones.Values
            .GroupBy(c => c)
            .Select(g => new ConteoEtiqueta(g.Key.ToString(), g.Count()))
            .OrderBy(x => x.Etiqueta, StringComparer.Ordinal)
            .ToList();

        return new DotacionReporte(
            Total(EstadoPersona.Activo), Total(EstadoPersona.Pasivo), Total(EstadoPersona.Preingreso),
            porEstado.Select(x => new ConteoEtiqueta(x.Estado.ToString(), x.Cantidad)).OrderBy(x => x.Etiqueta, StringComparer.Ordinal).ToList(),
            porUnidad, porCondicion);
    }

    public async Task<IReadOnlyList<DotacionFila>> DotacionDetalleAsync(long inst, DateOnly corte, CancellationToken ct = default)
    {
        var personas = await db.Personas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.Estado == EstadoPersona.Activo)
            .OrderBy(p => p.PrimerApellido).ThenBy(p => p.Nombre).ThenBy(p => p.Id)
            .ToListAsync(ct);
        var unidades = await NombresUnidad(inst, ct);
        var condiciones = await CondicionesVigentes(inst, corte, ct);
        // Todos los periodos de la institucion en una query; se agrupan en memoria por persona (sin N+1).
        var periodos = (await db.PeriodosNoComputables.AsNoTracking()
                .Where(x => x.InstitucionId == inst)
                .ToListAsync(ct))
            .GroupBy(x => x.PersonaId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return personas.Select(p =>
        {
            var ant = CalculadoraAntiguedad.Calcular(p.FechaBaseAntiguedad, corte,
                periodos.TryGetValue(p.Id, out var l) ? l : []);
            return new DotacionFila(
                p.NumeroIdentificacion, NombreCompleto(p), NombreDe(unidades, p.UnidadId), p.Estado.ToString(),
                condiciones.TryGetValue(p.Id, out var c) ? c.ToString() : "",
                p.FechaIngreso, ant.Anios, ant.Meses);
        }).ToList();
    }

    private async Task<Dictionary<long, Condicion>> CondicionesVigentes(long inst, DateOnly corte, CancellationToken ct)
    {
        var filas = await (
            from p in db.Personas.AsNoTracking()
            join n in db.Nombramientos.AsNoTracking() on p.Id equals n.PersonaId
            where p.InstitucionId == inst && p.Estado == EstadoPersona.Activo
                && n.InstitucionId == inst && n.VigenciaDesde <= corte && (n.VigenciaHasta == null || n.VigenciaHasta > corte)
            select new { p.Id, n.Condicion, n.VigenciaDesde }).ToListAsync(ct);
        return filas.GroupBy(x => x.Id)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.VigenciaDesde).First().Condicion);
    }

    private async Task<Dictionary<long, string>> NombresUnidad(long inst, CancellationToken ct) =>
        await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst)
            .Select(u => new { u.Id, u.Nombre }).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);

    private static string NombreDe(Dictionary<long, string> unidades, long? id) =>
        id is { } v && unidades.TryGetValue(v, out var n) ? n : SinUnidad;

    private static string NombreCompleto(Persona p) =>
        string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));

    // ---------------------------------------------------------------- Vacaciones (Task 3)

    public Task<VacacionesReporte> VacacionesAsync(long inst, DateOnly corte, CancellationToken ct = default) =>
        throw new NotImplementedException();

    public Task<IReadOnlyList<VacacionesFila>> VacacionesDetalleAsync(long inst, DateOnly corte, CancellationToken ct = default) =>
        throw new NotImplementedException();

    // ---------------------------------------------------------------- Permisos

    // "Del anio": una solicitud pertenece al anio si (FechaDesde ?? Fecha).Year == anio.
    private IQueryable<SolicitudPermiso> PermisosDelAnio(long inst, int anio)
    {
        var desde = new DateOnly(anio, 1, 1);
        var hasta = new DateOnly(anio + 1, 1, 1);
        return db.SolicitudesPermiso.AsNoTracking().Where(s => s.InstitucionId == inst
            && (s.FechaDesde ?? s.Fecha) >= desde && (s.FechaDesde ?? s.Fecha) < hasta);
    }

    public async Task<PermisosReporte> PermisosAsync(long inst, int anio, CancellationToken ct = default)
    {
        var tipos = await db.TiposPermiso.AsNoTracking().Where(t => t.InstitucionId == inst)
            .Select(t => new { t.Id, t.Nombre, t.UnidadMedida }).ToDictionaryAsync(t => t.Id, ct);

        var porTipo = await PermisosDelAnio(inst, anio)
            .Where(s => s.Estado == EstadoSolicitudPermiso.Aprobada)
            .GroupBy(s => s.TipoPermisoId)
            .Select(g => new { TipoId = g.Key, Cantidad = g.Sum(s => s.Cantidad), Solicitudes = g.Count() })
            .ToListAsync(ct);
        var porEstado = await PermisosDelAnio(inst, anio)
            .GroupBy(s => s.Estado)
            .Select(g => new { Estado = g.Key, Cantidad = g.Count() })
            .ToListAsync(ct);

        return new PermisosReporte(
            porTipo.Select(x => tipos.TryGetValue(x.TipoId, out var t)
                    ? new PermisosTipo(x.TipoId, t.Nombre, t.UnidadMedida.ToString(), x.Cantidad, x.Solicitudes)
                    : new PermisosTipo(x.TipoId, "(tipo " + x.TipoId.ToString(CultureInfo.InvariantCulture) + ")", "", x.Cantidad, x.Solicitudes))
                .OrderBy(x => x.Tipo, StringComparer.CurrentCulture).ToList(),
            porEstado.Select(x => new ConteoEtiqueta(x.Estado.ToString(), x.Cantidad)).OrderBy(x => x.Etiqueta, StringComparer.Ordinal).ToList());
    }

    // Detalle: TODAS las solicitudes del anio (cualquier estado) para que el CSV sea auditable.
    public async Task<IReadOnlyList<PermisosFila>> PermisosDetalleAsync(long inst, int anio, CancellationToken ct = default)
    {
        var tipos = await db.TiposPermiso.AsNoTracking().Where(t => t.InstitucionId == inst)
            .Select(t => new { t.Id, t.Nombre, t.UnidadMedida }).ToDictionaryAsync(t => t.Id, ct);
        var personas = await PersonasInstitucion(inst, ct);
        var solicitudes = await PermisosDelAnio(inst, anio)
            .OrderBy(s => s.FechaDesde ?? s.Fecha).ThenBy(s => s.Id).ToListAsync(ct);

        return solicitudes.Select(s =>
        {
            tipos.TryGetValue(s.TipoPermisoId, out var t);
            var (ident, nombre) = DatosPersona(personas, s.PersonaId);
            return new PermisosFila(ident, nombre, t?.Nombre ?? "", PeriodoPermiso(s), s.Cantidad,
                t?.UnidadMedida.ToString() ?? "", s.Estado.ToString());
        }).ToList();
    }

    private static string PeriodoPermiso(SolicitudPermiso s)
    {
        var inv = CultureInfo.InvariantCulture;
        if (s.FechaDesde is { } d)
            return $"{d.ToString("yyyy-MM-dd", inv)} a {(s.FechaHasta ?? d).ToString("yyyy-MM-dd", inv)}";
        if (s.Fecha is { } f)
            return $"{f.ToString("yyyy-MM-dd", inv)} {s.HoraInicio?.ToString("HH:mm", inv)}-{s.HoraFin?.ToString("HH:mm", inv)}";
        return "";
    }

    // ---------------------------------------------------------------- Incapacidades

    // "Del anio": FechaInicio.Year == anio.
    private IQueryable<Incapacidad> IncapacidadesDelAnio(long inst, int anio)
    {
        var desde = new DateOnly(anio, 1, 1);
        var hasta = new DateOnly(anio + 1, 1, 1);
        return db.Incapacidades.AsNoTracking()
            .Where(i => i.InstitucionId == inst && i.FechaInicio >= desde && i.FechaInicio < hasta);
    }

    public async Task<IncapacidadesReporte> IncapacidadesAsync(long inst, int anio, CancellationToken ct = default)
    {
        // Join por id sin filtrar Activo: resuelve tambien tipos desactivados.
        var tipos = await db.TiposIncapacidad.AsNoTracking().Where(t => t.InstitucionId == inst)
            .Select(t => new { t.Id, t.Nombre, t.Emisora }).ToDictionaryAsync(t => t.Id, ct);
        var grupos = await IncapacidadesDelAnio(inst, anio)
            .Where(i => i.Estado == EstadoIncapacidad.Registrada)
            .GroupBy(i => i.TipoIncapacidadId)
            .Select(g => new { TipoId = g.Key, Cantidad = g.Count(), Dias = g.Sum(i => i.Dias) })
            .ToListAsync(ct);
        return new IncapacidadesReporte(grupos.Select(x => tipos.TryGetValue(x.TipoId, out var t)
                ? new IncapacidadesGrupo(x.TipoId, t.Nombre, t.Emisora.ToString(), x.Cantidad, x.Dias)
                : new IncapacidadesGrupo(x.TipoId, "(tipo " + x.TipoId.ToString(CultureInfo.InvariantCulture) + ")", "", x.Cantidad, x.Dias))
            .OrderBy(x => x.Tipo, StringComparer.CurrentCulture).ToList());
    }

    // Detalle: todas las del anio, incluidas Anuladas (con su Estado) para auditoria.
    public async Task<IReadOnlyList<IncapacidadesFila>> IncapacidadesDetalleAsync(long inst, int anio, CancellationToken ct = default)
    {
        var tipos = await db.TiposIncapacidad.AsNoTracking().Where(t => t.InstitucionId == inst)
            .Select(t => new { t.Id, t.Nombre, t.Emisora }).ToDictionaryAsync(t => t.Id, ct);
        var personas = await PersonasInstitucion(inst, ct);
        var incs = await IncapacidadesDelAnio(inst, anio).OrderBy(i => i.FechaInicio).ThenBy(i => i.Id).ToListAsync(ct);
        return incs.Select(i =>
        {
            tipos.TryGetValue(i.TipoIncapacidadId, out var t);
            var (ident, nombre) = DatosPersona(personas, i.PersonaId);
            return new IncapacidadesFila(ident, nombre, t?.Nombre ?? "", t?.Emisora.ToString() ?? "",
                i.FechaInicio, i.FechaFin, i.Dias, i.Boleta, i.Estado.ToString());
        }).ToList();
    }

    // ---------------------------------------------------------------- Atestados (TPT: 5 tablas)

    public async Task<AtestadosReporte> AtestadosAsync(long inst, CancellationToken ct = default)
    {
        var conteos = new List<(EstadoVerificacion Estado, int Cantidad)>();
        async Task Agregar<T>(IQueryable<T> q) where T : Atestado
        {
            var r = await q.AsNoTracking().Where(a => a.InstitucionId == inst)
                .GroupBy(a => a.EstadoVerificacion)
                .Select(g => new { Estado = g.Key, Cantidad = g.Count() })
                .ToListAsync(ct);
            conteos.AddRange(r.Select(x => (x.Estado, x.Cantidad)));
        }
        await Agregar(db.GradosAcademicos);
        await Agregar(db.Certificaciones);
        await Agregar(db.Capacitaciones);
        await Agregar(db.ExperienciasLaborales);
        await Agregar(db.Idiomas);

        // Solo los estados presentes (los de conteo 0 se omiten).
        var porEstado = conteos.GroupBy(c => c.Estado)
            .Select(g => new ConteoEtiqueta(g.Key.ToString(), g.Sum(c => c.Cantidad)))
            .OrderBy(x => x.Etiqueta, StringComparer.Ordinal).ToList();
        var pendientes = conteos.Where(c => c.Estado is EstadoVerificacion.Pendiente or EstadoVerificacion.EnRevision).Sum(c => c.Cantidad);
        return new AtestadosReporte(porEstado, pendientes);
    }

    public async Task<IReadOnlyList<AtestadosFila>> AtestadosDetalleAsync(long inst, CancellationToken ct = default)
    {
        var personas = await PersonasInstitucion(inst, ct);
        var filas = new List<(string Tipo, long PersonaId, long Id, EstadoVerificacion Estado)>();
        async Task Agregar<T>(IQueryable<T> q, string tipo) where T : Atestado
        {
            var r = await q.AsNoTracking()
                .Where(a => a.InstitucionId == inst
                    && (a.EstadoVerificacion == EstadoVerificacion.Pendiente || a.EstadoVerificacion == EstadoVerificacion.EnRevision))
                .Select(a => new { a.PersonaId, a.Id, a.EstadoVerificacion })
                .ToListAsync(ct);
            filas.AddRange(r.Select(x => (tipo, x.PersonaId, x.Id, x.EstadoVerificacion)));
        }
        await Agregar(db.GradosAcademicos, "Grado academico");
        await Agregar(db.Certificaciones, "Certificacion");
        await Agregar(db.Capacitaciones, "Capacitacion");
        await Agregar(db.ExperienciasLaborales, "Experiencia laboral");
        await Agregar(db.Idiomas, "Idioma");

        return filas.Select(f =>
            {
                var (ident, nombre) = DatosPersona(personas, f.PersonaId);
                return (Fila: new AtestadosFila(ident, nombre, f.Tipo, f.Estado.ToString()), f.Id);
            })
            .OrderBy(x => x.Fila.Nombre, StringComparer.CurrentCulture).ThenBy(x => x.Fila.Tipo, StringComparer.Ordinal).ThenBy(x => x.Id)
            .Select(x => x.Fila).ToList();
    }

    // ---------------------------------------------------------------- Comunes

    private async Task<Dictionary<long, (string Identificacion, string Nombre)>> PersonasInstitucion(long inst, CancellationToken ct) =>
        (await db.Personas.AsNoTracking().Where(p => p.InstitucionId == inst)
            .Select(p => new { p.Id, p.NumeroIdentificacion, p.Nombre, p.PrimerApellido, p.SegundoApellido })
            .ToListAsync(ct))
        .ToDictionary(p => p.Id, p => (p.NumeroIdentificacion,
            string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }
                .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()))));

    private static (string Identificacion, string Nombre) DatosPersona(Dictionary<long, (string Identificacion, string Nombre)> d, long id) =>
        d.TryGetValue(id, out var v) ? v : ("", "");
}
