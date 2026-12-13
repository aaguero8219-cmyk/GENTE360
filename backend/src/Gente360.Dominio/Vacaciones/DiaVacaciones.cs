namespace Gente360.Dominio.Vacaciones;

/// <summary>Dia (o fraccion de dia) de una solicitud imputado a un periodo.</summary>
public class DiaVacaciones
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long SolicitudId { get; set; }
    public DateOnly Fecha { get; set; }
    public decimal Fraccion { get; set; }
    public long PeriodoId { get; set; }
}
