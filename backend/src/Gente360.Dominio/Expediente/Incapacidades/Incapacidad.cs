namespace Gente360.Dominio.Expediente.Incapacidades;

/// <summary>Incapacidad registrada por RH para una persona (sin flujo de aprobacion).</summary>
public class Incapacidad
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public long TipoIncapacidadId { get; set; }
    public string Boleta { get; set; } = "";
    public DateOnly FechaInicio { get; set; }
    public DateOnly FechaFin { get; set; }
    public int Dias { get; set; }
    public string? Diagnostico { get; set; }
    /// <summary>Incapacidad previa de la que esta es prorroga/continuacion.</summary>
    public long? IncapacidadOrigenId { get; set; }
    public string? Observacion { get; set; }
    public EstadoIncapacidad Estado { get; set; } = EstadoIncapacidad.Registrada;
    public long? CreadoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public long? AnuladaPor { get; set; }
    public DateTimeOffset? FechaAnulacion { get; set; }
    public string? MotivoAnulacion { get; set; }
    public long? PeriodoNoComputableId { get; set; }
}
