namespace Gente360.Dominio.Catalogos;

/// <summary>Nivel academico (catalogo GLOBAL de solo lectura para la app). Orden ascendente por jerarquia.</summary>
public class NivelAcademico
{
    public long Id { get; set; }
    public string Nombre { get; set; } = "";
    public int Orden { get; set; }
}
