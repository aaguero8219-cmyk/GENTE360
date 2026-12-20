namespace Gente360.Dominio.Catalogos;

/// <summary>Categoria salarial (catalogo por institucion, con RLS).</summary>
public class CategoriaSalarial
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string CodigoCategoria { get; set; } = "";
    public string? NivelSalarial { get; set; }
    public TipoCategoriaSalarial Tipo { get; set; } = TipoCategoriaSalarial.BaseMasPluses;
    public decimal? SalarioBase { get; set; }
    public decimal? MontoGlobal { get; set; }
    public string? ResolucionEscala { get; set; }
    public DateOnly VigenteDesde { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? VigenteHasta { get; set; }
    public bool Activo { get; set; } = true;
}
