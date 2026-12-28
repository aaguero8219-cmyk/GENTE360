namespace Gente360.Dominio.ManualPuestos;

/// <summary>Item de lista (competencia, experiencia, capacitacion, requisito legal) de una descripcion de puesto.</summary>
public class ItemDescripcionPuesto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long DescripcionPuestoId { get; set; }
    public TipoItemDescripcion Tipo { get; set; }
    public int Orden { get; set; }
    public string Texto { get; set; } = "";
}
