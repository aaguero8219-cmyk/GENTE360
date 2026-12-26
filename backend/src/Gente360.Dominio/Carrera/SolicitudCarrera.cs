namespace Gente360.Dominio.Carrera;

/// <summary>Tipo de solicitud de carrera: primer ingreso al incentivo, ajuste por puntos nuevos o traslado (continuidad).</summary>
public enum TipoSolicitud { Ingreso, Ajuste, Traslado }

/// <summary>Estado de la solicitud (maquina de estados del spec, seccion 10). Borrador no se usa al crear: la solicitud nace Recibida.</summary>
public enum EstadoSolicitud { Borrador, Recibida, EnEstudio, Devuelta, Resuelta, Denegada }

/// <summary>
/// Solicitud de reconocimiento de carrera profesional (Inc 27). Es tambien la Resolucion (spec 5.1): resuelta y firmada es el acto administrativo.
/// Task 13 solo crea (Recibida); estudio, resolucion y firma (Responsable/Resolutor/Firma/Documento/FechaResolucion) los llenan tareas posteriores.
/// </summary>
public class SolicitudCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public TipoSolicitud Tipo { get; set; }
    /// <summary>Instante de recibo (se guarda en UTC; la API lo presenta en hora de Costa Rica, UTC-6).</summary>
    public DateTimeOffset FechaRecibo { get; set; }
    public EstadoSolicitud Estado { get; set; } = EstadoSolicitud.Recibida;
    public long? ResponsableEstudioId { get; set; }
    public long? ResolutorId { get; set; }
    public long? FirmaId { get; set; }
    public long? DocumentoResolucionId { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    /// <summary>Detalle de la ultima devolucion (obligatorio al devolver; se limpia al reenviar, queda en bitacora).</summary>
    public string? MotivoDevolucion { get; set; }
    /// <summary>Ultimo dia (hora de Costa Rica) para que el solicitante responda a la devolucion.</summary>
    public DateOnly? PlazoDevolucion { get; set; }
}
