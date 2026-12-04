namespace Gente360.Dominio.Firma;

/// <summary>Registro local que liga un tramite de GENTE360 con un paquete de firma de RUBRICA.</summary>
public class SolicitudFirma
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    /// <summary>Persona cuyo expediente recibe el PDF firmado (la del tramite ligado). La fija quien crea la solicitud
    /// (T5/T7). Nullable para no romper filas que no archivan en un expediente; el callback la exige al cerrar Completada.</summary>
    public long? PersonaId { get; set; }
    public TipoFirma Tipo { get; set; }
    /// <summary>Referencia enviada a RUBRICA; unica por institucion (idempotencia de reintentos).</summary>
    public string ReferenciaExterna { get; set; } = "";
    public string? CodigoRubrica { get; set; }
    public EstadoFirma Estado { get; set; } = EstadoFirma.Enviada;
    /// <summary>JSON con los firmantes solicitados.</summary>
    public string FirmantesJson { get; set; } = "[]";
    /// <summary>Tipo del tramite ligado (p. ej. "constancia", "accion_personal").</summary>
    public string EntidadTipo { get; set; } = "";
    public long EntidadId { get; set; }
    public long? DocumentoFirmadoId { get; set; }
    /// <summary>Id del evento del callback que cerro la solicitud (idempotencia).</summary>
    public Guid? EventoId { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public DateTimeOffset? FechaCierre { get; set; }
}
