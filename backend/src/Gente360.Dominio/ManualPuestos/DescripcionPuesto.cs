namespace Gente360.Dominio.ManualPuestos;

/// <summary>
/// Una version de la descripcion de una clase de puesto (Manual de Puestos). Por clase hay a lo sumo una
/// Vigente y una abierta (Borrador/Pendiente/Devuelto), garantizado por indices unicos parciales.
/// </summary>
public class DescripcionPuesto
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long ClasePuestoId { get; set; }
    public int Version { get; set; }
    public EstadoDescripcionPuesto Estado { get; set; } = EstadoDescripcionPuesto.Borrador;
    public string CodigoClase { get; set; } = "";
    public string Proposito { get; set; } = "";
    public string ResultadosEsperados { get; set; } = "";
    public string ImpactoGestion { get; set; } = "";
    public string RelacionesTrabajo { get; set; } = "";
    public string ActivosEquipoMateriales { get; set; } = "";
    public string IndependenciaFuncional { get; set; } = "";
    public string? SupervisionEjercida { get; set; }
    public string MedioAmbiente { get; set; } = "";
    public string? ExigenciasFisicas { get; set; }
    public long? CatalogoGradoAcademicoId { get; set; }
    public bool PolizaFidelidad { get; set; }
    public string PersonalACargo { get; set; } = "";
    public string? Categoria { get; set; }
    public string? Observacion { get; set; }
    public long CreadoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public long? AprobadoPor { get; set; }
    public DateTimeOffset? FechaAprobacion { get; set; }
}
