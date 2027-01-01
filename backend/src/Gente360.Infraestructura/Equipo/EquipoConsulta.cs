using Gente360.Dominio.Equipo;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Anualidades;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Reportes;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Equipo;

/// <summary>
/// Agregados de la vista de jefatura. Misma semantica que <c>ReportesConsulta</c> (dotacion y vacaciones) pero acotada a un
/// conjunto de unidades. REGLA: toda consulta filtra por <c>InstitucionId == inst</c> ademas de la RLS y por las unidades
/// permitidas (nulo = total). Las personas sin unidad solo cuentan con alcance total.
/// </summary>
public sealed class EquipoConsulta(Gente360DbContext db, IPlazaRepositorio plazas) : IEquipoConsulta
{
    // Delegado delgado: la agregacion vive en el repositorio de plazas (no se duplica aqui).
    public Task<IReadOnlyList<PlazaDotacionUnidad>> PlazasAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default)
        => plazas.DotacionAsync(inst, unidades, corte, ct);

    private const string SinUnidad = "(sin unidad)";

    private IQueryable<Persona> PersonasEnAlcance(long inst, long[]? unidades)
    {
        var q = db.Personas.AsNoTracking().Where(p => p.InstitucionId == inst);
        return unidades is null ? q : q.Where(p => p.UnidadId != null && unidades.Contains(p.UnidadId.Value));
    }

    private static long[]? Arreglo(IReadOnlySet<long>? unidades) => unidades?.ToArray();

    public async Task<DotacionEquipo> DotacionAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default)
    {
        var ids = Arreglo(unidades);
        var porEstado = await PersonasEnAlcance(inst, ids)
            .GroupBy(p => p.Estado)
            .Select(g => new { Estado = g.Key, Cantidad = g.Count() })
            .ToListAsync(ct);
        int Total(EstadoPersona e) => porEstado.Where(x => x.Estado == e).Sum(x => x.Cantidad);

        var activasPorUnidad = await PersonasEnAlcance(inst, ids)
            .Where(p => p.Estado == EstadoPersona.Activo)
            .GroupBy(p => p.UnidadId)
            .Select(g => new { UnidadId = g.Key, Cantidad = g.Count() })
            .ToListAsync(ct);
        var nombres = await NombresUnidad(inst, ct);
        var porUnidad = activasPorUnidad
            .GroupBy(x => x.UnidadId is { } id && nombres.ContainsKey(id) ? x.UnidadId : null)
            .Select(g => new ConteoUnidad(g.Key, g.Key is { } id ? nombres[id] : SinUnidad, g.Sum(x => x.Cantidad)))
            .OrderBy(x => x.Unidad, StringComparer.Ordinal)
            .ToList();

        // Condicion del nombramiento vigente al corte (rango [desde, hasta)); sin nombramiento vigente no cuenta.
        var filas = await (
            from p in PersonasEnAlcance(inst, ids)
            join n in db.Nombramientos.AsNoTracking() on p.Id equals n.PersonaId
            where p.Estado == EstadoPersona.Activo
                && n.InstitucionId == inst && n.VigenciaDesde <= corte && (n.VigenciaHasta == null || n.VigenciaHasta > corte)
            select new { p.Id, n.Condicion, n.VigenciaDesde }).ToListAsync(ct);
        var porCondicion = filas.GroupBy(x => x.Id)
            .Select(g => g.OrderByDescending(x => x.VigenciaDesde).First().Condicion)
            .GroupBy(c => c)
            .Select(g => new ConteoEtiqueta(g.Key.ToString(), g.Count()))
            .OrderBy(x => x.Etiqueta, StringComparer.Ordinal)
            .ToList();

        return new DotacionEquipo(
            Total(EstadoPersona.Activo), Total(EstadoPersona.Pasivo), Total(EstadoPersona.Preingreso),
            porEstado.Select(x => new ConteoEtiqueta(x.Estado.ToString(), x.Cantidad)).OrderBy(x => x.Etiqueta, StringComparer.Ordinal).ToList(),
            porUnidad, porCondicion);
    }

    private sealed record FilaVac(long? UnidadId, decimal Devengado, decimal Reservado, decimal Disponible, decimal Consumido);

    /// <summary>
    /// Mismo enfoque batch que <c>ReportesConsulta.FilasVacaciones</c> (sin N+1): personas activas del alcance, programas con
    /// tramos, periodos no computables, reservado y consumido (GROUP BY) acotados a esas personas; devengado en memoria con el
    /// motor puro. Sin programa -> devengado 0; con programa disponible = devengado - reservado (sin recortar negativos).
    /// </summary>
    public async Task<VacacionesEquipo> VacacionesAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default)
    {
        var ids = Arreglo(unidades);
        var personas = await PersonasEnAlcance(inst, ids)
            .Where(p => p.Estado == EstadoPersona.Activo)
            .Select(p => new { p.Id, p.UnidadId, p.FechaBaseAntiguedad, p.FechaIngreso, p.ProgramaVacacionesId })
            .ToListAsync(ct);
        var personaIds = personas.Select(p => p.Id).ToArray();

        var programas = (await new ProgramaVacacionesRepositorio(db).ListarAsync(inst, ct)).ToDictionary(p => p.Id);
        var periodos = (await db.PeriodosNoComputables.AsNoTracking()
                .Where(x => x.InstitucionId == inst && personaIds.Contains(x.PersonaId)).ToListAsync(ct))
            .GroupBy(x => x.PersonaId).ToDictionary(g => g.Key, g => g.ToList());
        var reconocido = (await db.ReconocimientosAnualidad.AsNoTracking()
                .Where(x => x.InstitucionId == inst && x.Origen == OrigenAnualidad.OtraInstitucion && x.Estado == EstadoAnualidad.Aprobado && personaIds.Contains(x.PersonaId)).ToListAsync(ct))
            .ToLookup(x => x.PersonaId);
        var reservado = await db.SolicitudesVacaciones.AsNoTracking()
            .Where(s => s.InstitucionId == inst && personaIds.Contains(s.PersonaId)
                && (s.Estado == EstadoSolicitud.Solicitada || s.Estado == EstadoSolicitud.Aprobada))
            .GroupBy(s => s.PersonaId)
            .Select(g => new { PersonaId = g.Key, Suma = g.Sum(s => s.DiasHabiles) })
            .ToDictionaryAsync(x => x.PersonaId, x => x.Suma, ct);
        var desde = new DateOnly(corte.Year, 1, 1);
        var hasta = new DateOnly(corte.Year + 1, 1, 1);
        var consumido = await db.SolicitudesVacaciones.AsNoTracking()
            .Where(s => s.InstitucionId == inst && personaIds.Contains(s.PersonaId)
                && s.Estado == EstadoSolicitud.Aprobada && s.FechaDesde >= desde && s.FechaDesde < hasta)
            .GroupBy(s => s.PersonaId)
            .Select(g => new { PersonaId = g.Key, Suma = g.Sum(s => s.DiasHabiles) })
            .ToDictionaryAsync(x => x.PersonaId, x => x.Suma, ct);
        var nombres = await NombresUnidad(inst, ct);

        var filas = personas.Select(p =>
        {
            var res = reservado.GetValueOrDefault(p.Id);
            var cons = consumido.GetValueOrDefault(p.Id);
            if (p.ProgramaVacacionesId is not { } progId || !programas.TryGetValue(progId, out var prog))
                return new FilaVac(p.UnidadId, 0m, res, 0m, cons);
            var ant = CalculadoraAntiguedad.Calcular(p.FechaBaseAntiguedad, corte, periodos.TryGetValue(p.Id, out var l) ? l : []);
            var dev = MaterializadorPeriodos.Materializar(p.FechaBaseAntiguedad, prog.Tramos, ant,
                TiempoReconocido.Meses(p.FechaBaseAntiguedad, p.FechaIngreso, reconocido[p.Id])).Sum(x => x.Devengado);
            return new FilaVac(p.UnidadId, dev, res, dev - res, cons);
        }).ToList();

        var porUnidad = filas
            .GroupBy(f => f.UnidadId is { } id && nombres.ContainsKey(id) ? f.UnidadId : null)
            .Select(g => new VacacionesUnidadEquipo(g.Key, g.Key is { } id ? nombres[id] : SinUnidad,
                g.Sum(f => f.Devengado), g.Sum(f => f.Reservado), g.Sum(f => f.Disponible), g.Sum(f => f.Consumido)))
            .OrderBy(x => x.Unidad, StringComparer.Ordinal)
            .ToList();
        return new VacacionesEquipo(
            filas.Sum(f => f.Devengado), filas.Sum(f => f.Reservado), filas.Sum(f => f.Disponible), filas.Sum(f => f.Consumido),
            porUnidad);
    }

    /// <summary>
    /// Nombramientos a plazo fijo (por la unidad del nombramiento) e incapacidades registradas (por la unidad de la persona)
    /// que vencen en la ventana [hoy, hoy+dias]. Unidades nulo = total; un conjunto = solo esas unidades.
    /// </summary>
    public async Task<VencimientosEquipo> VencimientosAsync(long inst, IReadOnlySet<long>? unidades, DateOnly hoy, int dias, CancellationToken ct = default)
    {
        var ids = Arreglo(unidades);
        var limite = hoy.AddDays(dias);

        var nombramientos = db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.Condicion == Condicion.PlazoFijo
                && n.VigenciaHasta != null && n.VigenciaHasta >= hoy && n.VigenciaHasta <= limite);
        if (ids is not null) nombramientos = nombramientos.Where(n => n.UnidadId != null && ids.Contains(n.UnidadId.Value));
        var filasNomb = await (
            from n in nombramientos
            join p in db.Personas.AsNoTracking() on new { Id = n.PersonaId, Inst = n.InstitucionId } equals new { Id = p.Id, Inst = p.InstitucionId }
            orderby n.VigenciaHasta, p.PrimerApellido, p.Nombre
            select new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido, n.Puesto, n.UnidadId, Hasta = n.VigenciaHasta!.Value }).ToListAsync(ct);

        var personas = PersonasEnAlcance(inst, ids);
        var filasInc = await (
            from i in db.Incapacidades.AsNoTracking()
            join p in personas on i.PersonaId equals p.Id
            join t in db.TiposIncapacidad.AsNoTracking() on new { Id = i.TipoIncapacidadId, Inst = i.InstitucionId } equals new { Id = t.Id, Inst = t.InstitucionId }
            where i.InstitucionId == inst && i.Estado == EstadoIncapacidad.Registrada && i.FechaFin >= hoy && i.FechaFin <= limite
            orderby i.FechaFin, p.PrimerApellido, p.Nombre
            select new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.UnidadId, i.FechaFin, TipoNombre = t.Nombre }).ToListAsync(ct);

        static string Completo(string nombre, string a1, string? a2) => string.Join(" ", new[] { nombre, a1, a2 }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new VencimientosEquipo(
            filasNomb.Select(f => new NombramientoPorVencer(f.Id, Completo(f.Nombre, f.PrimerApellido, f.SegundoApellido), f.Puesto, f.UnidadId, f.Hasta)).ToList(),
            filasInc.Select(f => new IncapacidadPorTerminar(f.Id, Completo(f.Nombre, f.PrimerApellido, f.SegundoApellido), f.UnidadId, f.FechaFin, f.TipoNombre)).ToList());
    }

    private async Task<Dictionary<long, string>> NombresUnidad(long inst, CancellationToken ct) =>
        await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst)
            .Select(u => new { u.Id, u.Nombre }).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
}
