using Gente360.Dominio.Planillas.Insumos;

namespace Gente360.Dominio.Planillas.Pluses;

public enum EstadoPlusPuesto { Calculado, SinValores, SinEscala, SegunPersona, SegunCarrera, NoAplicaSalarioGlobal, SoloInformativo }

/// <summary>Valor vigente de una columna vigente. Numero es null solo en columnas Texto.</summary>
public sealed record ValorColumna(TipoDatoColumna TipoDato, ModoValor? Modo, decimal? Numero);

public sealed record ResultadoPlusPuesto(EstadoPlusPuesto Estado, decimal? MontoFijo, decimal? MontoPorUnidad);

/// <summary>Cálculo puro (sin BD) del monto de un plus asignado a un puesto. El orden de las comprobaciones es parte del contrato.</summary>
public static class CalculadorPlusPuesto
{
    public static ResultadoPlusPuesto Calcular(TipoPlus tipo, IReadOnlyList<ValorColumna> valores, decimal? salarioBase, EsquemaSalarial? esquema)
    {
        if (esquema == EsquemaSalarial.Global) return new(EstadoPlusPuesto.NoAplicaSalarioGlobal, null, null);
        if (tipo == TipoPlus.Puntos) return new(EstadoPlusPuesto.SegunCarrera, null, null);
        if (valores.Count == 0) return new(EstadoPlusPuesto.SinValores, null, null);

        var necesitaBase = valores.Any(v => EsAporte(v.TipoDato) && v.TipoDato != TipoDatoColumna.Monetario && v.Modo == ModoValor.Porcentaje);
        if (necesitaBase && salarioBase is null) return new(EstadoPlusPuesto.SinEscala, null, null);

        var fijas = valores.Where(v => v.TipoDato is TipoDatoColumna.Monetario or TipoDatoColumna.MontoOPorcentaje).ToList();
        var porUnidad = valores.Where(v => v.TipoDato == TipoDatoColumna.CantidadDeMontoOPorcentaje).ToList();

        decimal? fijo = fijas.Count > 0 ? fijas.Sum(v => Aporte(v, salarioBase)) : null;
        decimal? unidad = porUnidad.Count > 0 ? porUnidad.Sum(v => Aporte(v, salarioBase)) : null;

        if (fijo is not null) return new(EstadoPlusPuesto.Calculado, fijo, unidad);
        if (unidad is not null) return new(EstadoPlusPuesto.SegunPersona, null, unidad);
        return new(EstadoPlusPuesto.SoloInformativo, null, null);
    }

    /// <summary>Monto para una persona: MontoFijo + MontoPorUnidad × cantidad, a 2 decimales. Null si el estado no es Calculado ni SegunPersona.</summary>
    public static decimal? Calcular(TipoPlus tipo, IReadOnlyList<ValorColumna> valores, decimal? salarioBase, EsquemaSalarial? esquema, decimal cantidad)
    {
        return MontoPara(Calcular(tipo, valores, salarioBase, esquema), cantidad);
    }

    /// <summary>Regla unica del monto de una persona sobre un resultado ya calculado: fijo + por unidad x cantidad, a 2 decimales; null si el estado no paga.</summary>
    public static decimal? MontoPara(ResultadoPlusPuesto r, decimal cantidad)
    {
        if (r.Estado is not (EstadoPlusPuesto.Calculado or EstadoPlusPuesto.SegunPersona)) return null;
        return Math.Round((r.MontoFijo ?? 0m) + (r.MontoPorUnidad ?? 0m) * cantidad, 2, MidpointRounding.AwayFromZero);
    }

    private static bool EsAporte(TipoDatoColumna t) => t is not (TipoDatoColumna.Numerico or TipoDatoColumna.Texto);

    private static decimal Aporte(ValorColumna v, decimal? salarioBase)
    {
        var n = v.Numero ?? 0m;
        var valor = v.TipoDato != TipoDatoColumna.Monetario && v.Modo == ModoValor.Porcentaje ? salarioBase!.Value * n / 100m : n;
        return Math.Round(valor, 2, MidpointRounding.AwayFromZero);
    }
}
