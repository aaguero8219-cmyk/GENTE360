namespace Gente360.Dominio.Carrera;

/// <summary>Saldo de horas de capacitacion acumuladas por persona y modalidad, aun sin convertir en puntos (Inc 27).</summary>
public class SaldoHorasCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public ModalidadCurso Modalidad { get; set; }
    public decimal HorasRecibidas { get; set; }
    public decimal HorasUsadas { get; set; }
    public decimal HorasDisponibles { get; set; }
    public decimal HorasPerdidas { get; set; }
    public long? CursoOrigenId { get; set; }
}
