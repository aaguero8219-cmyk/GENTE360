namespace Gente360.Dominio.Vacaciones;

public class SolicitudVacaciones
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public DateOnly FechaDesde { get; set; }
    public DateOnly FechaHasta { get; set; }
    public decimal DiasHabiles { get; set; }
    public TipoBoleta Tipo { get; set; } = TipoBoleta.Madre;
    public long? BoletaMadreId { get; set; }
    public long? ProcesoColectivoId { get; set; }
    public EstadoSolicitud Estado { get; set; } = EstadoSolicitud.Solicitada;
    public string? Observacion { get; set; }
    public long SolicitadoPor { get; set; }
    public long? AprobadoPor { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
