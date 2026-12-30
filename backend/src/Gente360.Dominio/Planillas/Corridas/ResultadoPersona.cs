namespace Gente360.Dominio.Planillas.Corridas;

/// <summary>Resultado de una persona en una corrida (tabla planilla.resultado_persona), con copia de los insumos leidos.</summary>
public class ResultadoPersona
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long CorridaId { get; set; }
    public long PersonaId { get; set; }
    /// <summary>Ids de nombramiento separados por coma.</summary>
    public string NombramientoIds { get; set; } = "";
    public string InsumosJson { get; set; } = "{}";
    public string Huella { get; set; } = "";
    public decimal Bruto { get; set; }
    public decimal CargasPersona { get; set; }
    public decimal Renta { get; set; }
    public decimal OtrasRebajas { get; set; }
    public decimal Neto { get; set; }
    public decimal CargasPatronales { get; set; }
    public bool ConError { get; set; }
    public string? CodigoError { get; set; }
    public bool RequiereRevision { get; set; }
}
