namespace Gente360.Dominio.Carrera;

/// <summary>Tipo de solicitud de carrera: primer ingreso al incentivo, ajuste por puntos nuevos o traslado (continuidad).</summary>
public enum TipoSolicitud { Ingreso, Ajuste, Traslado }

/// <summary>Estado de la solicitud (maquina de estados del spec, seccion 10). Borrador no se usa al crear: la solicitud nace Recibida. EnFirma: aprobada y a la espera de la firma digital en RUBRICA (T19).</summary>
public enum EstadoSolicitud { Borrador, Recibida, EnEstudio, Devuelta, Resuelta, Denegada, EnFirma }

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
    /// <summary>Requisito del puesto indicado a mano por el analista cuando la clase no tiene manual vigente (T16): grado exigido (nombre del nivel).</summary>
    public string? RequisitoGrado { get; set; }
    /// <summary>Capacitaciones exigidas indicadas a mano, una por linea.</summary>
    public string? RequisitoCapacitaciones { get; set; }
    /// <summary>Fuente (norma o documento) del requisito indicado a mano.</summary>
    public string? RequisitoFuente { get; set; }
    /// <summary>Motivo de la denegacion (obligatorio al denegar).</summary>
    public string? MotivoDenegacion { get; set; }
    /// <summary>Ultimo dia (hora de Costa Rica) para presentar recurso contra la denegacion: 3 dias habiles (spec 10).</summary>
    public DateOnly? PlazoRecurso { get; set; }
    /// <summary>Como se aprobo: "stepup" (usuario + clave/TOTP) o "firma" (firma digital RUBRICA).</summary>
    public string? MetodoResolucion { get; set; }
    /// <summary>Cadena de aprobacion (tipo de Acciones de Personal) vigente en la configuracion al recibirse la solicitud; se congela: cambiar la configuracion despues no la altera (T21).</summary>
    public long? TipoAprobacionId { get; set; }
}
