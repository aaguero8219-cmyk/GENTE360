namespace Gente360.Dominio.HorasExtra;

/// <summary>Una linea por dia de la solicitud.</summary>
public class DetalleHoraExtra
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long SolicitudId { get; set; }
    public DateOnly Fecha { get; set; }
    public decimal Horas { get; set; }
    public TipoHoraExtra Tipo { get; set; }
    /// <summary>Snapshot del factor segun el tipo.</summary>
    public decimal FactorAplicado { get; set; }
    /// <summary>SalarioBaseSnapshot / DivisorSnapshot x FactorAplicado x Horas.</summary>
    public decimal CostoEstimado { get; set; }
    /// <summary>Aviso: horas de la jornada del dia + Horas supera el tope diario.</summary>
    public bool ExcedeTope { get; set; }
}
