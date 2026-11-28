namespace Gente360.Dominio.Catalogos;

/// <summary>Institucion educativa (catalogo GLOBAL de solo lectura para la app).</summary>
public class InstitucionEducativa
{
    public long Id { get; set; }
    public string Nombre { get; set; } = "";
    public string? PaisCodigo { get; set; }
}
