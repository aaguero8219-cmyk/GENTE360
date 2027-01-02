namespace Gente360.Dominio.Expediente.Anualidades;

/// <summary>De donde proviene el tiempo que se reconoce: servicio en esta institucion o en otra entidad.</summary>
public enum OrigenAnualidad { Institucion, OtraInstitucion }

/// <summary>Registrado espera la decision de otra persona; solo Aprobado cuenta como reconocido.</summary>
public enum EstadoAnualidad { Registrado, Aprobado, Rechazado, Anulado }

/// <summary>
/// Reconocimiento de anualidades de una persona (Inc 39). Institucion: cubre los anios de servicio
/// [PrimerAnio, PrimerAnio + Cantidad). OtraInstitucion: tiempo servido en otra entidad entre Desde y Hasta (inclusivos).
/// Es un registro del expediente: no cambia por si solo el pago ni el saldo de vacaciones.
/// </summary>
public class ReconocimientoAnualidad
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public OrigenAnualidad Origen { get; set; }
    /// <summary>Nombre de la otra institucion (solo OtraInstitucion).</summary>
    public string? Entidad { get; set; }
    /// <summary>Primer anio de servicio que cubre (solo Institucion).</summary>
    public int? PrimerAnio { get; set; }
    public DateOnly? Desde { get; set; }
    public DateOnly? Hasta { get; set; }
    public int Cantidad { get; set; }
    public DateOnly Rige { get; set; }
    /// <summary>Numero de resolucion u oficio que lo sustenta.</summary>
    public string Resolucion { get; set; } = "";
    /// <summary>Documento del expediente de la misma persona que lo respalda.</summary>
    public long? DocumentoId { get; set; }
    public string? Observacion { get; set; }
    public EstadoAnualidad Estado { get; set; } = EstadoAnualidad.Registrado;
    public long RegistradoPor { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? FechaResolucion { get; set; }
    /// <summary>Motivo del rechazo o de la anulacion.</summary>
    public string? MotivoResolucion { get; set; }

    public bool Activo => Estado is EstadoAnualidad.Registrado or EstadoAnualidad.Aprobado;
    public int? UltimoAnio => PrimerAnio + Cantidad - 1;
}
