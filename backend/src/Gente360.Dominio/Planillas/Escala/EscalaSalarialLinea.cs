using Gente360.Dominio.Catalogos;

namespace Gente360.Dominio.Planillas.Escala;

/// <summary>Una categoria dentro de una escala: congela Profesional y Tipo al armar, con el monto anterior y el resultante.</summary>
public class EscalaSalarialLinea
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long EscalaId { get; set; }
    public long CategoriaSalarialId { get; set; }
    public bool Profesional { get; set; }
    public TipoCategoriaSalarial Tipo { get; set; }
    public decimal? MontoBaseAnterior { get; set; }
    public decimal? MontoGlobalAnterior { get; set; }
    public decimal? MontoBase { get; set; }
    public decimal? MontoGlobal { get; set; }
    public bool AjustadaAMano { get; set; }
    /// <summary>Marca de baja en borrador: la categoria dejo de entrar (la fila se conserva; no hay DELETE).</summary>
    public DateTimeOffset? RetiradaEn { get; set; }
}
