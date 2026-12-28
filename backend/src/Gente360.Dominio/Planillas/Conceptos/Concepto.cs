namespace Gente360.Dominio.Planillas.Conceptos;

/// <summary>
/// Concepto de planilla de UNA institucion (tabla planilla.concepto, RLS aislamiento_institucion). Solo lleva lo que
/// no cambia con el tiempo: codigo (unico por institucion, repetible entre instituciones), nombre y naturaleza. Todo lo
/// versionable (efectos, tipo de calculo, parametro, orden, norma, vigencia) vive en <see cref="ConceptoVersion"/>.
/// La BD impide cambiar codigo, naturaleza, institucion y autoria de un concepto existente.
/// </summary>
public class Concepto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public NaturalezaConcepto Naturaleza { get; set; }
    public long CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }

    public List<ConceptoVersion> Versiones { get; set; } = [];
}
