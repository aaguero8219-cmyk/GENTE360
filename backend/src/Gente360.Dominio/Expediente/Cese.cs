namespace Gente360.Dominio.Expediente;

/// <summary>Cese de una persona (RF-EXP-12): motivo, fecha y accion de personal. Es un registro historico, no se edita.</summary>
public class Cese
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public long? NombramientoId { get; set; }
    public string Motivo { get; set; } = "";
    public DateOnly Fecha { get; set; }
    public string? NumeroAccionPersonal { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
