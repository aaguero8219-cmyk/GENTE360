namespace Gente360.Infraestructura.Persistencia;

/// <summary>
/// SOPORTE DE PRUEBAS: tabla minima para verificar RLS. Las tablas de dominio reales
/// con institucion_id y RLS llegan en tareas posteriores.
/// </summary>
public class InstitucionDemoRls
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
}
