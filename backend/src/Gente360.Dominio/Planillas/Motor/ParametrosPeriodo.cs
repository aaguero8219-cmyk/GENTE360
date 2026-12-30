using Gente360.Dominio.Planillas.Configuracion;

namespace Gente360.Dominio.Planillas.Motor;

public sealed record TramoRenta(decimal Desde, decimal? Hasta, decimal Tasa);

public sealed record ParametrosPeriodo(
    IReadOnlyDictionary<string, decimal> Tasas,
    IReadOnlyList<TramoRenta>? Renta,
    decimal? CreditoHijo,
    decimal? CreditoConyuge,
    decimal? MinimoInembargable,
    IReadOnlyDictionary<string, decimal>? LimitesRebajo,
    IReadOnlySet<string> SinValidar,
    IReadOnlySet<string>? CambianEnPeriodo = null);

/// <summary>NumeroEnMes: 1 o 2 en quincenal.</summary>
public sealed record PeriodoCalculo(DateOnly Desde, DateOnly Hasta, FrecuenciaPago Frecuencia, int NumeroEnMes)
{
    /// <summary>
    /// Unica derivacion de NumeroEnMes (la usan el armador y el llamador del motor): quincenal 1 si inicia el dia 1, 2 si el 16 (el
    /// calendario no admite otro inicio; otro dia da 0 y el motor responde frecuencia_no_soportada). Otras frecuencias: 1.
    /// </summary>
    public static PeriodoCalculo De(Gente360.Dominio.Planillas.Insumos.PeriodoPago p) =>
        new(p.Desde, p.Hasta, p.Frecuencia, p.Frecuencia == FrecuenciaPago.Quincenal ? p.Desde.Day switch { 1 => 1, 16 => 2, _ => 0 } : 1);
}
