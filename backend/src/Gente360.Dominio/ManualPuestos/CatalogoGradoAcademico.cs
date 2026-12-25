namespace Gente360.Dominio.ManualPuestos;

/// <summary>
/// Catalogo de grados academicos del Manual de Puestos (RQ 08-02): editable por cada institucion (con RLS).
/// No confundir con el catalogo global NivelAcademico ni con el atestado por persona GradoAcademico.
/// </summary>
public class CatalogoGradoAcademico
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public TipoCategoriaGrado TipoCategoria { get; set; }
    public bool Activo { get; set; } = true;
}
