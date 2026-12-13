namespace Gente360.Dominio.Vacaciones;

/// <summary>Saldo de un periodo acumulado. Disponible = Devengado - Consumido + Reintegrado.</summary>
public sealed record SaldoPeriodo(
    int AnioOrdinal, DateOnly FechaInicio, DateOnly? FechaFin, bool Cerrado,
    decimal Devengado, decimal Consumido, decimal Reintegrado, decimal Disponible, long PeriodoId = 0);

public sealed record SaldoVacaciones(IReadOnlyList<SaldoPeriodo> Periodos, decimal TotalDisponible, bool TienePrograma);
