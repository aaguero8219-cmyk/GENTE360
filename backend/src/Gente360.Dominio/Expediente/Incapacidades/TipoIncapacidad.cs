namespace Gente360.Dominio.Expediente.Incapacidades;

/// <summary>Catalogo parametrizable por institucion de tipos de incapacidad (CCSS/INS).</summary>
public class TipoIncapacidad
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public string Codigo { get; set; } = "";
    public EmisoraIncapacidad Emisora { get; set; }
    /// <summary>Porcentaje de subsidio que cubre la emisora; null = no definido.</summary>
    public decimal? PorcentajeSubsidio { get; set; }
    /// <summary>Dias de complemento institucional; null = no aplica.</summary>
    public int? DiasComplemento { get; set; }
    /// <summary>Si false, la incapacidad genera un periodo no computable para la antiguedad.</summary>
    public bool CuentaAntiguedad { get; set; }
    public bool Activo { get; set; } = true;
}
