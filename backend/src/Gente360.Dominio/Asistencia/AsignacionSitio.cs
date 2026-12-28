namespace Gente360.Dominio.Asistencia;

/// <summary>
/// Sitio asignado a una unidad o a una persona (exactamente uno de UnidadId/PersonaId no nulo).
/// Rango semiabierto [VigenciaDesde, VigenciaHasta); hasta null = abierta.
/// </summary>
public class AsignacionSitio
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long SitioTrabajoId { get; set; }
    public long? UnidadId { get; set; }
    public long? PersonaId { get; set; }
    public DateOnly VigenciaDesde { get; set; }
    public DateOnly? VigenciaHasta { get; set; }
}
