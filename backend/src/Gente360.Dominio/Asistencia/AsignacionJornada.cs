namespace Gente360.Dominio.Asistencia;

/// <summary>Jornada vigente de una persona. Rango semiabierto [VigenciaDesde, VigenciaHasta); hasta null = abierta.</summary>
public class AsignacionJornada
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public long JornadaId { get; set; }
    public DateOnly VigenciaDesde { get; set; }
    public DateOnly? VigenciaHasta { get; set; }
}
