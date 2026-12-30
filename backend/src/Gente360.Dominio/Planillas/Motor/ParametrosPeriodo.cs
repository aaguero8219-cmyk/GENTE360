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
    IReadOnlySet<string> SinValidar);

/// <summary>NumeroEnMes: 1 o 2 en quincenal.</summary>
public sealed record PeriodoCalculo(DateOnly Desde, DateOnly Hasta, FrecuenciaPago Frecuencia, int NumeroEnMes);
