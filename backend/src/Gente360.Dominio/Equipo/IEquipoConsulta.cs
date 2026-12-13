using Gente360.Dominio.Plazas;
using Gente360.Dominio.Reportes;

namespace Gente360.Dominio.Equipo;

// Agregados del equipo (Inc 10). Reusan solo los conteos genericos de Reportes (ConteoEtiqueta/ConteoUnidad);
// las formas de dotacion y vacaciones son propias para no acoplar la vista de jefatura al modulo de reportes.
public sealed record DotacionEquipo(
    int TotalActivos, int TotalPasivos, int TotalPreingreso,
    IReadOnlyList<ConteoEtiqueta> PorEstado,
    IReadOnlyList<ConteoUnidad> PorUnidad,
    IReadOnlyList<ConteoEtiqueta> PorCondicion);

public sealed record VacacionesUnidadEquipo(
    long? UnidadId, string Unidad, decimal Devengado, decimal Reservado, decimal Disponible, decimal Consumido);

public sealed record VacacionesEquipo(
    decimal TotalDevengado, decimal TotalReservado, decimal TotalDisponible, decimal TotalConsumido,
    IReadOnlyList<VacacionesUnidadEquipo> PorUnidad);

/// <summary>Nombramiento a plazo fijo proximo a vencer (poblacion del actor).</summary>
public sealed record NombramientoPorVencer(long PersonaId, string PersonaNombre, string Puesto, long? UnidadId, DateOnly VigenciaHasta);

/// <summary>Incapacidad registrada proxima a terminar (poblacion del actor).</summary>
public sealed record IncapacidadPorTerminar(long PersonaId, string PersonaNombre, long? UnidadId, DateOnly FechaFin, string TipoNombre);

public sealed record VencimientosEquipo(
    IReadOnlyList<NombramientoPorVencer> Nombramientos, IReadOnlyList<IncapacidadPorTerminar> Incapacidades);

/// <summary>Resumen del equipo = dotacion + vacaciones, ambos acotados a la poblacion del actor.</summary>
public sealed record EquipoResumen(DotacionEquipo Dotacion, VacacionesEquipo Vacaciones);

/// <summary>
/// Agregados acotados a la poblacion visible del actor. <c>unidades</c> nulo = alcance total; un conjunto = solo las
/// personas cuya unidad esta en el conjunto (un conjunto vacio no cuenta a nadie: falla cerrada).
/// </summary>
public interface IEquipoConsulta
{
    Task<DotacionEquipo> DotacionAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default);
    Task<VacacionesEquipo> VacacionesAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default);
    /// <summary>Nombramientos PlazoFijo e incapacidades Registradas que vencen en [hoy, hoy+dias], ordenados por fecha ascendente.</summary>
    Task<VencimientosEquipo> VencimientosAsync(long inst, IReadOnlySet<long>? unidades, DateOnly hoy, int dias, CancellationToken ct = default);
    /// <summary>Dotacion de plazas presupuestadas (solo lectura) de las unidades indicadas; nulo = toda la institucion.</summary>
    Task<IReadOnlyList<PlazaDotacionUnidad>> PlazasAsync(long inst, IReadOnlySet<long>? unidades, DateOnly corte, CancellationToken ct = default);
}
