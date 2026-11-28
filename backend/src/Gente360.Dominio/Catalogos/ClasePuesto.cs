namespace Gente360.Dominio.Catalogos;

/// <summary>Clase de puesto (catalogo por institucion, con RLS).</summary>
public class ClasePuesto : ICatalogoSimple
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public bool Activo { get; set; } = true;
}
