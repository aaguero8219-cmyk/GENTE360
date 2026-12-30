using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;

namespace Gente360.Dominio.Planillas.Rebajos;

/// <summary>
/// Rebaja de la persona (pension, embargo o voluntaria; tabla planilla.rebajo_persona) con el mismo ciclo Propuesto, Aprobado o
/// Rechazado que los demas insumos. Varias rebajas distintas rigen a la vez.
/// </summary>
public class RebajoPersona : InsumoPropuesto
{
    public long ConceptoId { get; set; }
    public FormaRebajo Forma { get; set; }
    /// <summary>Monto mensual (MontoFijo).</summary>
    public decimal? Monto { get; set; }
    /// <summary>Tasa sobre el neto legal (Porcentaje), 0 &lt; tasa &lt;= 1.</summary>
    public decimal? Tasa { get; set; }
    public decimal? SaldoInicial { get; set; }
    public string BeneficiarioNombre { get; set; } = "";
    public string BeneficiarioIdentificacion { get; set; } = "";
    public string? Referencia { get; set; }
    public DateOnly RecibidoEn { get; set; }
    public long? LoteId { get; set; }
}
