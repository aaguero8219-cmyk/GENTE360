namespace Gente360.Dominio.Constancias;

/// <summary>Constancia emitida (tabla del tenant, con RLS). Incluye el snapshot de datos y la referencia al PDF.</summary>
public class ConstanciaEmitida
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public TipoConstancia Tipo { get; set; }
    /// <summary>Numero oficial CONST-AAAA-NNNNNN, secuencial por (institucion, anio).</summary>
    public string Numero { get; set; } = "";
    /// <summary>Token aleatorio URL-safe de 128 bits para la verificacion publica.</summary>
    public string Codigo { get; set; } = "";
    public string HuellaSha256 { get; set; } = "";
    /// <summary>Referencia al PDF en el almacen de objetos.</summary>
    public string ReferenciaObjeto { get; set; } = "";
    public string ContenidoSnapshotJson { get; set; } = "";
    public EstadoConstancia Estado { get; set; } = EstadoConstancia.Vigente;
    public long EmitidoPor { get; set; }
    public DateTimeOffset FechaEmision { get; set; }
    public long? AnuladoPor { get; set; }
    public DateTimeOffset? FechaAnulacion { get; set; }
    public string? MotivoAnulacion { get; set; }
}
