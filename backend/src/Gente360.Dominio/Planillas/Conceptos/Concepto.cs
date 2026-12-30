namespace Gente360.Dominio.Planillas.Conceptos;

/// <summary>
/// Concepto de planilla de UNA institucion (tabla planilla.concepto, RLS aislamiento_institucion). Solo lleva lo que
/// no cambia con el tiempo: codigo (unico por institucion, repetible entre instituciones), nombre, naturaleza y origen. Todo lo
/// versionable (efectos, tipo de calculo, parametro, orden, norma, vigencia) vive en <see cref="ConceptoVersion"/>.
/// La BD impide cambiar codigo, naturaleza, origen, institucion y autoria de un concepto existente.
/// </summary>
public class Concepto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public NaturalezaConcepto Naturaleza { get; set; }
    public OrigenConcepto Origen { get; set; } = OrigenConcepto.General;
    /// <summary>Clase de rebaja: obligatoria si la naturaleza es Rebajo, nula en otro caso; no cambia tras el alta.</summary>
    public ClaseRebajo? ClaseRebajo { get; set; }
    public long CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }

    public List<ConceptoVersion> Versiones { get; set; } = [];
}
