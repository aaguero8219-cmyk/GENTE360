namespace Gente360.Dominio.Planillas.Pluses;

/// <summary>
/// Columna de la estructura de un plus salarial (tabla planilla.columna_estructura_plus). Cuelga del plus por FK
/// compuesta (plus_id, institucion_id): nunca puede apuntar a un plus de otra institucion. La estructura se
/// reemplaza completa: las columnas anteriores no se borran, quedan retiradas (ninguna tabla de planilla permite DELETE a la app).
/// </summary>
public class ColumnaEstructuraPlus
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PlusId { get; set; }
    public string Nombre { get; set; } = "";
    public TipoDatoColumna TipoDato { get; set; }
    public int Orden { get; set; }
    /// <summary>Momento en que dejo de formar parte de la estructura; null = vigente.</summary>
    public DateTimeOffset? RetiradaEn { get; set; }
}
