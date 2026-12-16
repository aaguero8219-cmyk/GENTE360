namespace Gente360.Dominio.Expediente;

public enum TipoIdentificacion { Cedula, Dimex, Pasaporte }

public enum EstadoPersona { Preingreso, Activo, Pasivo }

/// <summary>
/// Expediente unico de una persona dentro de una institucion (RLS por institucion). El reingreso reabre
/// el mismo expediente (Pasivo -> Activo) en lugar de crear uno nuevo.
/// </summary>
public class Persona
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public TipoIdentificacion TipoIdentificacion { get; set; }
    public string NumeroIdentificacion { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string PrimerApellido { get; set; } = "";
    public string? SegundoApellido { get; set; }
    public DateOnly? FechaNacimiento { get; set; }
    public string? Correo { get; set; }
    public string? Telefono { get; set; }
    public string? Direccion { get; set; }
    public long? UnidadId { get; set; }
    public EstadoPersona Estado { get; set; } = EstadoPersona.Activo;
    public DateOnly FechaIngreso { get; set; }
    public DateOnly FechaBaseAntiguedad { get; set; }
    /// <summary>jsonb: arreglo de contactos de emergencia (solo se guarda y se muestra).</summary>
    public string ContactosEmergenciaJson { get; set; } = "[]";
    /// <summary>jsonb: arreglo de beneficiarios (solo se guarda y se muestra).</summary>
    public string BeneficiariosJson { get; set; } = "[]";
    /// <summary>jsonb: campos adicionales definidos por la institucion (solo se guarda y se muestra).</summary>
    public string CamposAdicionalesJson { get; set; } = "{}";
    /// <summary>Programa de vacaciones asignado (null = sin programa).</summary>
    public long? ProgramaVacacionesId { get; set; }
    public string? EstadoCivil { get; set; }
    public string? Nacionalidad { get; set; }
    public string? Sexo { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
