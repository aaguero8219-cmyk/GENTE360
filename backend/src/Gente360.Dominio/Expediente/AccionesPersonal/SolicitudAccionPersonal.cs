namespace Gente360.Dominio.Expediente.AccionesPersonal;

/// <summary>
/// Solicitud de accion de personal. Los campos Puesto/Clase/Especialidad/UnidadId/Jornada/Condicion describen el
/// nombramiento DESTINO (Clase aqui es la clase de puesto, no la ClaseMovimiento del tipo de accion).
/// </summary>
public class SolicitudAccionPersonal
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public long TipoAccionPersonalId { get; set; }
    public string Puesto { get; set; } = "";
    public string Clase { get; set; } = "";
    public string? Especialidad { get; set; }
    public long? UnidadId { get; set; }
    public string Jornada { get; set; } = "";
    public Condicion Condicion { get; set; }
    public DateOnly FechaEfectiva { get; set; }
    /// <summary>Fin de vigencia del nombramiento destino (obligatorio en una pr\u00f3rroga de plazo fijo; nulo = indefinido).</summary>
    public DateOnly? VigenciaHastaDestino { get; set; }
    /// <summary>Plaza que ocupar\u00e1 el nombramiento destino (se valida al aplicar: Activa + calce Unidad/Clase/Jornada).</summary>
    public long? PlazaIdDestino { get; set; }
    public string? NumeroAccionPersonal { get; set; }
    public string? Justificacion { get; set; }
    public EstadoSolicitudAccion Estado { get; set; }
    public int NivelActual { get; set; }
    public long SolicitadoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    public string? MotivoRechazo { get; set; }
    public long? NombramientoResultanteId { get; set; }
    /// <summary>Documento de la resoluci\u00f3n firmada en R\u00daBRICA, archivada en el expediente (Inc 14, 7.2). La liga el cierre
    /// del callback al completarse la firma; se conserva aunque el nombramiento quede pendiente de aplicar.</summary>
    public long? ResolucionDocumentoId { get; set; }
    /// <summary>Número de la escala salarial que generó la acción (Inc 38); nulo en las acciones creadas a mano.</summary>
    public int? EscalaNumero { get; set; }
}
