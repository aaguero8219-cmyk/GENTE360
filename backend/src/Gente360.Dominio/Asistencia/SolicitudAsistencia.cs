namespace Gente360.Dominio.Asistencia;

/// <summary>
/// Solicitud de correccion de marca o de justificacion de ausencia. A diferencia de <see cref="Marca"/> tiene ciclo de
/// vida (Solicitada, luego Aprobada, Rechazada o Cancelada), por eso el rol de la app tiene el CRUD completo.
/// </summary>
public class SolicitudAsistencia
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public DateOnly Fecha { get; set; }
    public TipoSolicitudAsistencia Tipo { get; set; }
    public TimeOnly? HoraEntradaPropuesta { get; set; }
    public TimeOnly? HoraSalidaPropuesta { get; set; }
    public string Motivo { get; set; } = "";
    /// <summary>Motivo del catalogo (opcional); <see cref="Motivo"/> sigue siendo el texto libre.</summary>
    public long? MotivoId { get; set; }
    public EstadoSolicitudAsistencia Estado { get; set; } = EstadoSolicitudAsistencia.Solicitada;
    public string SolicitadoPor { get; set; } = "";
    public string? ResueltoPor { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    public string? MotivoResolucion { get; set; }
}
