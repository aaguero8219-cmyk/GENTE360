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

    /// <summary>
    /// El nombramiento vigente en rige_desde con el que la fila SE APLICO (se fija al aplicar, una vez). La reversion solo procede
    /// si el nombramiento vigente en rige es OTRO y de otra categoria: una plaza reclasificada en sitio no revierte (revision C-1).
    /// </summary>
    public long? NombramientoAplicadoId { get; set; }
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

    // Vinculo del traslado a salario global (solo AumentoConTraslado aplicado; decision del usuario del 31-12-2026: el traslado
    // se acota al tramo ganado si la persona cambia de categoria despues de rige). Se fijan al aplicar, junto con aplicado_en.

    /// <summary>Perfil de pago (Compuesto) que el traslado cerró en <c>rige_desde</c>.</summary>
    public long? PerfilAnteriorId { get; set; }
    /// <summary>Perfil de pago Global que abrió el traslado.</summary>
    public long? PerfilGlobalId { get; set; }
    /// <summary>Componentes (pluses) que el traslado cerró en <c>rige_desde</c>; vacío si no cerró ninguno.</summary>
    public long[]? ComponentesCerrados { get; set; }
    /// <summary>
    /// Fecha (fin del tramo ganado) desde la que el traslado se acotó: el perfil Global termina ahí y desde ahí siguen el perfil
    /// anterior y los pluses cerrados (filas de continuación). Null = el traslado sigue abierto. Se fija una sola vez.
    /// </summary>
    public DateOnly? RestituidoDesde { get; set; }

    /// <summary>
    /// Motivo (sin montos) con que se anuló una fila ya aplicada: la persona cambió de categoría en o antes de rige y el aumento se
    /// revirtió (decisión del usuario del 1 de enero de 2027). Null en las demás filas (la anulación sin aplicar no lo exige).
    /// </summary>
    public string? MotivoAnulacion { get; set; }
}
