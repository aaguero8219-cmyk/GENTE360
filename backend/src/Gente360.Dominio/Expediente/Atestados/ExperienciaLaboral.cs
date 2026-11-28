namespace Gente360.Dominio.Expediente.Atestados;

/// <summary>Experiencia laboral previa (RF-EXP-08).</summary>
public class ExperienciaLaboral : Atestado
{
    public string Empleador { get; set; } = "";
    public string Puesto { get; set; } = "";
    public bool SectorPublico { get; set; }
    public DateOnly FechaInicio { get; set; }
    public DateOnly? FechaFin { get; set; }
    public string? Descripcion { get; set; }
}
