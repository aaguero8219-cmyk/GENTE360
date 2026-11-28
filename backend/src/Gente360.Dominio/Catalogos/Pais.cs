namespace Gente360.Dominio.Catalogos;

/// <summary>Pais (catalogo GLOBAL de solo lectura para la app; codigo ISO 3166-1 alfa-2).</summary>
public class Pais
{
    public long Id { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
}
