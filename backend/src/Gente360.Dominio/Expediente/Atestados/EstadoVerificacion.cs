namespace Gente360.Dominio.Expediente.Atestados;

/// <summary>Estado de verificacion documental. Todo atestado nace Pendiente; las transiciones las maneja el modulo de verificacion (permiso atestados.verificar).</summary>
public enum EstadoVerificacion { Pendiente, EnRevision, Verificado, Rechazado, RequiereSubsanacion }

/// <summary>Base comun de los atestados de una persona.</summary>
public abstract class Atestado
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public EstadoVerificacion EstadoVerificacion { get; set; } = EstadoVerificacion.Pendiente;
    public DateTimeOffset FechaCreacion { get; set; }
    public long? CreadoPor { get; set; }
    public long? EnRevisionPor { get; set; }
    public long? VerificadoPor { get; set; }
    public DateTimeOffset? FechaVerificacion { get; set; }
    public string? Observacion { get; set; }
}
