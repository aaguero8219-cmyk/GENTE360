namespace Gente360.Dominio.Asistencia;

/// <summary>Horario de una jornada para un dia de la semana (uno por jornada y dia).</summary>
public class JornadaDia
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long JornadaId { get; set; }
    public DiaSemana DiaSemana { get; set; }
    public bool EsLaborable { get; set; }
    public TimeOnly HoraEntrada { get; set; }
    public TimeOnly HoraSalida { get; set; }
    public TimeOnly? InicioAlmuerzo { get; set; }
    public TimeOnly? FinAlmuerzo { get; set; }
}
