namespace Gente360.Dominio.Expediente.Atestados;

public enum TipoExperiencia { Profesional, Tecnica, Docente, Jefatura }

/// <summary>Experiencia laboral interna o externa (RF-EXP-06).</summary>
public class ExperienciaLaboral : Atestado
{
    public string Empleador { get; set; } = "";
    public bool Interna { get; set; }
    public bool SectorPublico { get; set; }
    public string Puesto { get; set; } = "";
    public TipoExperiencia Tipo { get; set; }
    public DateOnly FechaInicio { get; set; }
    public DateOnly? FechaFin { get; set; }
    /// <summary>Funciones desempenadas.</summary>
    public string? Descripcion { get; set; }
    /// <summary>Referencia textual de la constancia (el PDF vive en el modulo documental).</summary>
    public string? Constancia { get; set; }
}
