namespace Gente360.Dominio.Organigrama;

/// <summary>Tipo de unidad organizativa (Junta Directiva, Direccion, Departamento...), por institucion con RLS.</summary>
public class TipoUnidad
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    /// <summary>Nivel jerarquico sugerido (0 = cima) para las unidades de este tipo.</summary>
    public int NivelDefault { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
}
