namespace Gente360.Dominio.Planillas.Rebajos;

/// <summary>Carga de rebajas por archivo (tabla planilla.lote_rebajos). La misma huella no se carga dos veces mientras no este rechazada.</summary>
public class LoteRebajos
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public string NombreArchivo { get; set; } = "";
    /// <summary>SHA-256 del contenido en hexadecimal (64 caracteres).</summary>
    public string Huella { get; set; } = "";
    public int FilasLeidas { get; set; }
    public int FilasValidas { get; set; }
    public int FilasError { get; set; }
    public EstadoLote Estado { get; set; } = EstadoLote.Cargado;
    public long CargadoPor { get; set; }
    public DateTimeOffset CargadoEn { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }
    public string? MotivoRechazo { get; set; }
}

/// <summary>Fila con error de un lote. El mensaje nunca lleva montos.</summary>
public class LoteRebajosError
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long LoteId { get; set; }
    public int Fila { get; set; }
    public string Columna { get; set; } = "";
    public string Mensaje { get; set; } = "";
}
