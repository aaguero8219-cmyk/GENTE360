namespace Gente360.Dominio.Permisos;

/// <summary>Catalogo parametrizable por institucion de tipos de permiso/licencia.</summary>
public class TipoPermiso
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    public string Codigo { get; set; } = "";
    public bool ConGoce { get; set; }
    public UnidadMedidaPermiso UnidadMedida { get; set; }
    /// <summary>Solo puede ser true si UnidadMedida == Dias y ConGoce == false.</summary>
    public bool AfectaAntiguedad { get; set; }
    /// <summary>Null = ilimitado; en dias (tipo-dias) u horas (tipo-horas).</summary>
    public decimal? TopeAnual { get; set; }
    public bool RequiereJustificacion { get; set; }
    public bool Activo { get; set; } = true;
}
