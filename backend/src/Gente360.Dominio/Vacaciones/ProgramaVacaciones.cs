namespace Gente360.Dominio.Vacaciones;

/// <summary>Programa de vacaciones de una institucion: tramos de antiguedad con sus dias habiles por anio.</summary>
public class ProgramaVacaciones
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public bool Activo { get; set; } = true;
    public List<TramoVacaciones> Tramos { get; set; } = [];
}
