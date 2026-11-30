namespace Gente360.Dominio.Vacaciones;

public class SolicitudVacaciones
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public DateOnly FechaDesde { get; set; }
    public DateOnly FechaHasta { get; set; }
    public int DiasHabiles { get; set; }
    public EstadoSolicitud Estado { get; set; } = EstadoSolicitud.Solicitada;
    public string? Observacion { get; set; }
    public long SolicitadoPor { get; set; }
    public long? AprobadoPor { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
