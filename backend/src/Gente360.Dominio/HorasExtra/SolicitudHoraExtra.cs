namespace Gente360.Dominio.HorasExtra;

/// <summary>Cabecera del tramite de horas extra.</summary>
public class SolicitudHoraExtra
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    /// <summary>Funcionario que trabajara la extra.</summary>
    public long PersonaId { get; set; }
    /// <summary>Snapshot de la unidad del nombramiento vigente al crear.</summary>
    public long? UnidadId { get; set; }
    /// <summary>Jefatura que solicita.</summary>
    public long ProponentePersonaId { get; set; }
    public string Justificacion { get; set; } = "";
    public EstadoSolicitudHoraExtra Estado { get; set; }
    public int NivelActual { get; set; }
    public decimal TotalHoras { get; set; }
    public decimal CostoEstimadoTotal { get; set; }
    /// <summary>Salario base mensual bruto en colones (Plaza.MontoBase) al crear.</summary>
    public decimal SalarioBaseSnapshot { get; set; }
    public int DivisorSnapshot { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    /// <summary>Usuario que resolvio (aprobo el ultimo nivel, rechazo o cancelo).</summary>
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    public string? MotivoRechazo { get; set; }
}
