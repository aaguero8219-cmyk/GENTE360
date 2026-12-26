namespace Gente360.Dominio.Carrera;

/// <summary>
/// Novedad de carrera profesional que consume planilla (Inc 27, tercer registro de la arquitectura). Agregado con estado:
/// todo es inmutable salvo <see cref="EstadoEntrega"/> (Pendiente a Entregada) y <see cref="FechaEntrega"/>.
/// </summary>
public class NovedadCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public long? ReconocimientoId { get; set; }
    public TipoNovedad Tipo { get; set; }
    public decimal Puntos { get; set; }
    public decimal Valor { get; set; }
    public decimal Proporcion { get; set; }
    public DateOnly FechaEfectiva { get; set; }
    public EstadoEntrega EstadoEntrega { get; set; } = EstadoEntrega.Pendiente;
    public DateOnly? FechaEntrega { get; set; }
}
