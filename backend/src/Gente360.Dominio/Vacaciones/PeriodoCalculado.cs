namespace Gente360.Dominio.Vacaciones;

/// <summary>Periodo de vacaciones calculado (nominal por fecha base + ordinal). FechaFin nula = en curso.</summary>
public sealed record PeriodoCalculado(
    int AnioOrdinal, DateOnly FechaInicio, DateOnly? FechaFin, bool Cerrado, decimal Devengado);
