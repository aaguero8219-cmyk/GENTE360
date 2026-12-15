namespace Gente360.Dominio.Expediente;

/// <summary>Condicion de discapacidad de una persona (una fila por persona; dato sensible, RLS por institucion).</summary>
public class CondicionDiscapacidad
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public bool TieneDiscapacidad { get; set; }
    public string? Tipo { get; set; }
    public string? Descripcion { get; set; }
    public string? AjustesRazonables { get; set; }
    public long? DocumentoDictamenId { get; set; }
    public string Confidencialidad { get; set; } = "confidencial";
    public long? RegistradoPor { get; set; }
    public DateTimeOffset FechaRegistro { get; set; }
    public long? ActualizadoPor { get; set; }
    public DateTimeOffset FechaActualizacion { get; set; }
}
