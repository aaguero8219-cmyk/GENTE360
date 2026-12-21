namespace Gente360.Dominio.Organigrama;

public enum AlcanceDelegacion { Todos, PorTramite }

public enum MotivoDelegacion { Vacaciones, Incapacidad, Permiso, Recargo, Permanente }

/// <summary>Manual = registrada por un gestor; AutoAusencia = reservado (no se crea en v1).</summary>
public enum OrigenDelegacion { Manual, AutoAusencia }

/// <summary>
/// Delegacion/suplencia de aprobaciones con vigencia: rango [VigenciaDesde, VigenciaHasta), hasta nulo = abierta.
/// Alcance Todos cubre todo tramite; PorTramite lo limita a <see cref="TipoTramite"/>.
/// </summary>
public class DelegacionAprobacion
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaDeleganteId { get; set; }
    public long PersonaSuplenteId { get; set; }
    public AlcanceDelegacion Alcance { get; set; }
    public string? TipoTramite { get; set; }
    public DateOnly VigenciaDesde { get; set; }
    public DateOnly? VigenciaHasta { get; set; }
    public MotivoDelegacion Motivo { get; set; }
    public OrigenDelegacion Origen { get; set; }
    public decimal? LimiteMonto { get; set; }
    public string? Observacion { get; set; }
    public long? RegistradoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
