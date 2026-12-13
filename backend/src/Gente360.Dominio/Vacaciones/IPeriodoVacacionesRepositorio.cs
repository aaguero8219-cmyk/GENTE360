namespace Gente360.Dominio.Vacaciones;

public interface IPeriodoVacacionesRepositorio
{
    /// <summary>Idempotente por (persona, AnioOrdinal): inserta los periodos faltantes, cierra el que ya cerro y asegura el en curso. Devuelve todos, por AnioOrdinal.</summary>
    Task<IReadOnlyList<PeriodoVacaciones>> AsegurarAsync(long inst, long personaId, IReadOnlyList<PeriodoCalculado> calculados, CancellationToken ct = default);
    /// <summary>Suma de dias de movimientos NO anulados por periodo (consumo, reintegro).</summary>
    Task<IReadOnlyDictionary<long, (decimal Consumido, decimal Reintegrado)>> MovimientosPorPeriodoAsync(long inst, long personaId, CancellationToken ct = default);
}
