namespace Gente360.Dominio.Catalogos;

/// <summary>Tipo documental del expediente (catalogo por institucion, con RLS).</summary>
public class TipoDocumental : ICatalogoSimple
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public bool Activo { get; set; } = true;
}
