namespace Gente360.Dominio.Asistencia;

/// <summary>
/// Snapshot persistido del resultado de la calculadora para un dia de una persona.
/// Unico por (InstitucionId, PersonaId, Fecha); se re-escribe (upsert) cada vez que se recalcula.
/// </summary>
public class DiaAsistencia
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public DateOnly Fecha { get; set; }
    public EstadoDia Estado { get; set; }
    public TimeOnly? HoraEntradaEfectiva { get; set; }
    public TimeOnly? HoraSalidaEfectiva { get; set; }
    public int? MinutosTarde { get; set; }
    public int? MinutosSalidaTemprana { get; set; }
    public bool Justificado { get; set; }
    public string? Cobertura { get; set; }
    public DateTimeOffset Procesado { get; set; }
}
