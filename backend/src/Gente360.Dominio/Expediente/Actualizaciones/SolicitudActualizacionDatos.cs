namespace Gente360.Dominio.Expediente.Actualizaciones;

/// <summary>Solicitud de la persona para cambiar datos sensibles; la resuelve RH.</summary>
public class SolicitudActualizacionDatos
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    /// <summary>JSON de <see cref="CambiosDatos"/> (solo los campos que cambian).</summary>
    public string CambiosJson { get; set; } = "{}";
    /// <summary>JSON con los valores vigentes al solicitar (para auditoria).</summary>
    public string ValoresAnterioresJson { get; set; } = "{}";
    public string? Justificacion { get; set; }
    public EstadoSolicitudActualizacion Estado { get; set; } = EstadoSolicitudActualizacion.Solicitada;
    public long SolicitadoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    public string? MotivoResolucion { get; set; }
}
