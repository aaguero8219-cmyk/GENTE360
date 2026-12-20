namespace Gente360.Dominio.Catalogos;

/// <summary>Clase de puesto (catalogo por institucion, con RLS), con estrato, nivel y regimen.</summary>
public class ClasePuesto : ICatalogoSimple
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Codigo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public bool Activo { get; set; } = true;
    public string Estrato { get; set; } = "";
    public int? NivelNumerico { get; set; }
    public string? Subnivel { get; set; }
    public bool EsClaseAncha { get; set; }
    public long? ClaseAnchaPadreId { get; set; }
    public RegimenClasificacion Regimen { get; set; } = RegimenClasificacion.ServicioCivil;
    public long? CategoriaSalarialId { get; set; }
    public string? FuenteNormativa { get; set; }
    public DateOnly VigenteDesde { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? VigenteHasta { get; set; }
}
