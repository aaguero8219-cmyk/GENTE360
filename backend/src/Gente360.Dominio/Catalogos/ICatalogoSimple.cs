namespace Gente360.Dominio.Catalogos;

/// <summary>Catalogo por institucion con forma codigo + nombre + activo.</summary>
public interface ICatalogoSimple
{
    long Id { get; set; }
    long InstitucionId { get; set; }
    string Codigo { get; set; }
    string Nombre { get; set; }
    bool Activo { get; set; }
}
