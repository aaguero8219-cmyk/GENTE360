namespace Gente360.Dominio.Vacaciones;

/// <summary>Consumo o reintegro de dias contra un periodo.</summary>
public class MovimientoVacaciones
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PeriodoId { get; set; }
    public long SolicitudId { get; set; }
    public TipoMovimiento Tipo { get; set; }
    public decimal Dias { get; set; }
    public bool Anulado { get; set; }
    public DateTimeOffset Fecha { get; set; }
    public long CreadoPor { get; set; }
}
