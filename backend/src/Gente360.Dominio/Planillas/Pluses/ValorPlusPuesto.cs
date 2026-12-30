namespace Gente360.Dominio.Planillas.Pluses;

/// <summary>Cómo se interpreta el valor numérico de una columna de plus: monto en colones o porcentaje del salario base.</summary>
public enum ModoValor { Monto, Porcentaje }

/// <summary>
/// Valor de una columna de la estructura de un plus, para un plus asignado a un puesto, con vigencia (tabla
/// planilla.valor_plus_puesto). <see cref="VigenteHasta"/> es EXCLUSIVO: rige en [VigenteDesde, VigenteHasta). Si es igual a
/// <see cref="VigenteDesde"/> el valor está anulado (rango vacío). Una fila solo admite cerrarse (vigente_hasta, cerrado_por,
/// cerrado_en); lo demás lo impide un trigger. Exactamente uno de <see cref="ValorNumero"/> / <see cref="ValorTexto"/>.
/// </summary>
public class ValorPlusPuesto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PlusPuestoId { get; set; }
    public long ColumnaId { get; set; }
    public ModoValor? Modo { get; set; }
    public decimal? ValorNumero { get; set; }
    public string? ValorTexto { get; set; }
    public DateOnly VigenteDesde { get; set; }
    public DateOnly? VigenteHasta { get; set; }
    public long RegistradoPor { get; set; }
    public DateTimeOffset RegistradoEn { get; set; }
    public long? CerradoPor { get; set; }
    public DateTimeOffset? CerradoEn { get; set; }
}
