namespace Gente360.Dominio.Vacaciones;

/// <summary>Persona habilitada para aprobar vacaciones de una unidad (y sus descendientes).</summary>
public class AprobadorVacaciones
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long UnidadId { get; set; }
    public long PersonaId { get; set; }
}
