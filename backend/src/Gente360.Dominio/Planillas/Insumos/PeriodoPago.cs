using Gente360.Dominio.Planillas.Configuracion;

namespace Gente360.Dominio.Planillas.Insumos;

public enum EstadoPeriodo
{
    Abierto,
    Cerrado,
}

/// <summary>
/// Periodo de pago de UNA institucion (tabla planilla.periodo_pago, RLS). Desde y Hasta son INCLUSIVOS. Los periodos son
/// continuos: la BD rechaza traslapes y dias sin cubrir. Tras crearlo solo cambian el corte, las fechas de pago y el estado.
/// </summary>
public class PeriodoPago
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    /// <summary>Anio al que pertenece: el de su primer dia.</summary>
    public int Anio { get; set; }
    /// <summary>Correlativo dentro del anio.</summary>
    public int Numero { get; set; }
    public FrecuenciaPago Frecuencia { get; set; }
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    /// <summary>Ultimo dia para registrar novedades del periodo.</summary>
    public DateOnly CorteNovedades { get; set; }
    public DateOnly FechaPago { get; set; }
    /// <summary>Pago del adelanto de mitad de mes (solo Mensual); null = el periodo no lleva adelanto.</summary>
    public DateOnly? FechaAdelanto { get; set; }
    public EstadoPeriodo Estado { get; set; } = EstadoPeriodo.Abierto;
    public long CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}
