namespace Gente360.Dominio.Vacaciones;

public class TramoProcesoColectivo
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long ProcesoId { get; set; }
    public DateOnly FechaDesde { get; set; }
    public DateOnly FechaHasta { get; set; }
}
