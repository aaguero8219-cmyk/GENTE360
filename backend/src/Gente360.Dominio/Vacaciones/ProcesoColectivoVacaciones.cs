namespace Gente360.Dominio.Vacaciones;

public class ProcesoColectivoVacaciones
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public EstadoProcesoColectivo Estado { get; set; } = EstadoProcesoColectivo.Borrador;
    public long GeneradoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public long? AprobadoPor { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    public string? Observacion { get; set; }
    public List<TramoProcesoColectivo> Tramos { get; set; } = [];
    public List<ParticipanteProcesoColectivo> Participantes { get; set; } = [];
}
