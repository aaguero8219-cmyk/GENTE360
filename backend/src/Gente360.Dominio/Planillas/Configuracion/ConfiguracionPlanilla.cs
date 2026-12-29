namespace Gente360.Dominio.Planillas.Configuracion;

/// <summary>
/// Configuracion de planilla de UNA institucion (tabla planilla.configuracion_planilla, unica por institucion, RLS
/// aislamiento_institucion). Validacion: el tipo de institucion y la frecuencia de pago solo los fija la institucion
/// de forma explicita (no nulos = validados); el periodo de aguinaldo puede venir PROPUESTO por el
/// <see cref="PaqueteInstitucional"/> y solo queda validado cuando la institucion lo envia explicitamente
/// (<see cref="AguinaldoValidado"/>). Lo no validado aparece en la lista de pendientes.
/// </summary>
public class ConfiguracionPlanilla
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public TipoInstitucionPublica? TipoInstitucion { get; set; }

    /// <summary>Mes (1-12) en que inicia el periodo de calculo del aguinaldo.</summary>
    public int? AguinaldoMesInicio { get; set; }

    /// <summary>false mientras el mes de aguinaldo sea solo la propuesta del paquete.</summary>
    public bool AguinaldoValidado { get; set; }

    public FrecuenciaPago? FrecuenciaPago { get; set; }

    /// <summary>Decimales a los que se redondea el pago (0 a 2); null = sin definir.</summary>
    public int? RedondeoDecimales { get; set; }

    /// <summary>Solo con frecuencia Mensual: a mitad de mes se paga un adelanto del mismo periodo. No cambia el periodo de calculo.</summary>
    public bool AdelantoQuincenal { get; set; }

    /// <summary>Usuario que valida los requisitos de los creditos fiscales; null = sin designar y ningun credito puede resolverse.</summary>
    public long? ResponsableCreditosId { get; set; }

    public long ActualizadoPor { get; set; }
    public DateTimeOffset ActualizadoEn { get; set; }
}
