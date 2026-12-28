namespace Gente360.Dominio.Planillas.Pluses;

/// <summary>
/// Resolución legal de un puesto (spec Inc 30 §6.5): un plus salarial asignado a una plaza. La fila vigente es la que tiene
/// <see cref="RetiradoEn"/> nulo; la misma tabla es el historial (una fila cerrada no se borra ni se edita). La FK a
/// <c>public.plaza (id, institucion_id)</c> se crea por SQL en la migración (cruza de esquema y de contexto).
/// </summary>
public class PlusPuesto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PlazaId { get; set; }
    public long PlusId { get; set; }
    public DateTimeOffset AsignadoEn { get; set; }
    public long? AsignadoPor { get; set; }
    public string ObservacionAsignacion { get; set; } = "";
    public DateTimeOffset? RetiradoEn { get; set; }
    public long? RetiradoPor { get; set; }
    public string? ObservacionRetiro { get; set; }
}
