namespace Gente360.Dominio.Expediente.Atestados;

public enum NivelMcer { A1, A2, B1, B2, C1, C2 }

/// <summary>Dominio de un idioma (escala MCER) y colegiatura opcional (RF-EXP-09).</summary>
public class Idioma : Atestado
{
    public string Nombre { get; set; } = "";
    public NivelMcer Nivel { get; set; }
    public string? Constancia { get; set; }
    public string? Colegio { get; set; }
    public string? NumeroCarne { get; set; }
    public string? EstadoColegiatura { get; set; }
    public DateOnly? FechaVencimientoColegiatura { get; set; }
}
