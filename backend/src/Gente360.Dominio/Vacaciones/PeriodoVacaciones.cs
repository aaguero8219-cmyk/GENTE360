namespace Gente360.Dominio.Vacaciones;

/// <summary>Periodo de vacaciones acumulado de una persona (un anio ordinal de servicio).</summary>
public class PeriodoVacaciones
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public int AnioOrdinal { get; set; }
    public DateOnly FechaInicio { get; set; }
    public DateOnly? FechaFin { get; set; }
    public decimal Devengado { get; set; }
    public bool Cerrado { get; set; }
}
