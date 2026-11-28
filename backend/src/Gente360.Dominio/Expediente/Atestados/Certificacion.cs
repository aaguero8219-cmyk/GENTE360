namespace Gente360.Dominio.Expediente.Atestados;

/// <summary>Certificacion profesional o tecnica (RF-EXP-06).</summary>
public class Certificacion : Atestado
{
    public string Nombre { get; set; } = "";
    public string EntidadEmisora { get; set; } = "";
    public string? NumeroCertificado { get; set; }
    public DateOnly? FechaEmision { get; set; }
    public DateOnly? FechaVencimiento { get; set; }
}
