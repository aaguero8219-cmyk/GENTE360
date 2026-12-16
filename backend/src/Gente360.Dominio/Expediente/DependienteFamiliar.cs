namespace Gente360.Dominio.Expediente;

/// <summary>Dependiente / familiar de una persona (RLS por institucion).</summary>
public class DependienteFamiliar
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public string Nombre { get; set; } = "";
    public string TipoIdentificacion { get; set; } = "";
    public string NumeroIdentificacion { get; set; } = "";
    public string Parentesco { get; set; } = "";
    public DateOnly? FechaNacimiento { get; set; }
    public bool EsCargaFamiliar { get; set; }
    public bool TieneDiscapacidad { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset? FechaBaja { get; set; }
    public long? CreadoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
