namespace Gente360.Dominio.Expediente.Antiguedad;

/// <summary>
/// Antiguedad descompuesta en anios y meses completos de calendario, mas semanas y dias del resto.
/// <paramref name="DiasTotales"/> son los dias naturales computables; <paramref name="DiasNoComputables"/> los descontados.
/// </summary>
public sealed record Antiguedad(int Anios, int Meses, int Semanas, int Dias, int DiasTotales, int DiasNoComputables);
