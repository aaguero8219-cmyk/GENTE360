namespace Gente360.Dominio.Expediente;

/// <summary>Registro de un documento de ingreso de una persona (hoja de delincuencia, dictamen, etc.; RLS por institucion).</summary>
public class DocumentoIngreso
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public string Tipo { get; set; } = "";
    public DateOnly FechaEmision { get; set; }
    public DateOnly? FechaVencimiento { get; set; }
    public long? DocumentoId { get; set; }
    public string? Observacion { get; set; }
    public string Estado { get; set; } = EstadoDocumentoIngreso.Registrado;
    public long? RegistradoPor { get; set; }
    public DateTimeOffset FechaRegistro { get; set; }
    public long? AnuladoPor { get; set; }
    public DateTimeOffset? FechaAnulacion { get; set; }
    public string? MotivoAnulacion { get; set; }
}
