namespace Gente360.Dominio.Planillas.Pluses;

/// <summary>
/// Plus salarial del catalogo de UNA institucion (tabla planilla.plus_salarial, RLS aislamiento_institucion). El codigo es
/// unico por institucion y, junto con la institucion y la autoria, no cambia tras el alta (lo impide un trigger). La
/// estructura de datos que se captura por persona se describe en <see cref="Columnas"/>.
/// </summary>
public class PlusSalarial
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public TipoPlus Tipo { get; set; }
    public bool Activo { get; set; } = true;

    /// <summary>
    /// Concepto de planilla que paga este plus (define cotizacion, renta, aguinaldo y forma de calculo). Null = sin
    /// configurar: no se paga. La BD solo admite conceptos de Pago, de la misma institucion y de origen General.
    /// </summary>
    public long? ConceptoId { get; set; }

    public long CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }

    public List<ColumnaEstructuraPlus> Columnas { get; set; } = [];
}
