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
    long? UnidadId, string Unidad, decimal Devengado, int Reservado, decimal Disponible, int Consumido);

public sealed record VacacionesEquipo(
    decimal TotalDevengado, int TotalReservado, decimal TotalDisponible, int TotalConsumido,
    IReadOnlyList<VacacionesUnidadEquipo> PorUnidad);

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
}
