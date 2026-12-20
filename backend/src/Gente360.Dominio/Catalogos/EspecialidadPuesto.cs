namespace Gente360.Dominio.Catalogos;

/// <summary>Especialidad de una clase de puesto (catalogo por institucion, con RLS).</summary>
public class EspecialidadPuesto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public long? ClaseDePuestoId { get; set; }
    public string? RequisitosAcademicos { get; set; }
    public bool ColegioProfesionalRequerido { get; set; }
    public DateOnly VigenteDesde { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? VigenteHasta { get; set; }
    public bool Activo { get; set; } = true;
}
