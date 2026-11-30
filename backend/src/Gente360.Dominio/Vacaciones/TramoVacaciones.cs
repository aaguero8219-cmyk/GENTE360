namespace Gente360.Dominio.Vacaciones;

/// <summary>Tramo de un programa: a partir de DesdeMeses de antiguedad se ganan DiasHabilesPorAnio.</summary>
public class TramoVacaciones
{
    public long Id { get; set; }
    public long ProgramaId { get; set; }
    public long InstitucionId { get; set; }
    public int DesdeMeses { get; set; }
    public decimal DiasHabilesPorAnio { get; set; }
}
