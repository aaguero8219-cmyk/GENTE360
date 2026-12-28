namespace Gente360.Dominio.Planillas.Conceptos;

/// <summary>
/// Forma de calcular un concepto. <see cref="Formula"/> (lenguaje cerrado interpretado) llega con el motor de calculo:
/// hasta entonces la API la rechaza con 400 y la BD no la admite (ck_concepto_version_tipo_calculo).
/// </summary>
public enum TipoCalculo
{
    MontoMensual,
    Porcentaje,
    CantidadPorValor,
    Formula,
}
