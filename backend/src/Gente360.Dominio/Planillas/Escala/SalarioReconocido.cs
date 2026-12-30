using Gente360.Dominio.Planillas.Insumos;

namespace Gente360.Dominio.Planillas.Escala;

/// <summary>Resultado de aplicar una escala a una persona y categoría (Inc 38).</summary>
public enum ResultadoAumento { Aumento, AumentoConTraslado, SinCambio, Congelado }

/// <summary>
/// Salario reconocido por una escala a una persona en una categoría (tabla <c>planilla.salario_reconocido</c>, Inc 38).
/// Cuelga de la acción de personal que la escala generó. Inmutable salvo aplicarla o anularla una sola vez (trigger
/// <c>proteger_salario_reconocido</c>). <c>generado_*</c> es auditoría; <c>aplicado_por</c> nulo = sistema (callback RÚBRICA).
/// </summary>
public class SalarioReconocido
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long AccionId { get; set; }
    public long PersonaId { get; set; }
    public long CategoriaSalarialId { get; set; }
    public long NombramientoId { get; set; }
    public long EscalaId { get; set; }
    public ResultadoAumento Resultado { get; set; }
    public EsquemaSalarial EsquemaAnterior { get; set; }
    public EsquemaSalarial EsquemaNuevo { get; set; }
    public decimal MontoAnterior { get; set; }
    public decimal MontoNuevo { get; set; }
    public decimal? CompuestoAnterior { get; set; }
    public decimal? CompuestoProyectado { get; set; }
    public decimal? MontoGlobalCategoria { get; set; }
    public DateOnly RigeDesde { get; set; }
    public long GeneradoPor { get; set; }
    public DateTimeOffset GeneradoEn { get; set; }
    public DateTimeOffset? AplicadoEn { get; set; }
    public long? AplicadoPor { get; set; }
    public DateTimeOffset? AnuladoEn { get; set; }
}
