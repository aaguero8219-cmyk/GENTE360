namespace Gente360.Dominio.Planillas.Parametros;

/// <summary>Forma del valor de un parametro nacional (ver <see cref="ValorParametro"/>).</summary>
public enum TipoParametro
{
    /// <summary>Tasa en [0, 1], hasta 6 decimales (numeric(9,6)).</summary>
    Tasa,
    /// <summary>Monto no negativo, hasta 2 decimales (numeric(18,2)).</summary>
    Monto,
    /// <summary>Tramos ordenados y continuos, iniciados en 0 y con solo el ultimo abierto.</summary>
    Tramos,
}
