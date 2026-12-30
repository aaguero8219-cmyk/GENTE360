namespace Gente360.Dominio.Planillas.Corridas;

/// <summary>Alerta de un resultado (tabla planilla.resultado_alerta). El mensaje nunca lleva montos.</summary>
public class ResultadoAlerta
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long ResultadoId { get; set; }
    public string Codigo { get; set; } = "";
    public string Mensaje { get; set; } = "";
}
