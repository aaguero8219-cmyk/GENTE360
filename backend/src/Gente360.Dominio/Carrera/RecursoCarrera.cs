namespace Gente360.Dominio.Carrera;

/// <summary>Tipo de recurso contra la resolucion (denegacion): revocatoria ante quien resolvio o apelacion ante el superior.</summary>
public enum TipoRecurso { Revocatoria, Apelacion }

/// <summary>Resultado del recurso: acogido (se reconoce, con el rige de la resolucion impugnada) o rechazado.</summary>
public enum ResultadoRecurso { Acogido, Rechazado }

/// <summary>
/// Recurso de impugnacion contra una solicitud de carrera denegada (Inc 27, T23; spec 5.1 y 10). Una sola impugnacion por resolucion.
/// <see cref="Plazo"/> = ultimo dia habil (3 dias habiles con los feriados de la institucion, a partir de la notificacion);
/// <see cref="Extemporaneo"/> se marca si <see cref="Fecha"/> (hora de Costa Rica) lo excede: se registra, pero no puede acogerse.
/// </summary>
public class RecursoCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long SolicitudId { get; set; }
    public TipoRecurso Tipo { get; set; }
    public DateOnly Fecha { get; set; }
    public DateOnly Plazo { get; set; }
    public ResultadoRecurso? Resultado { get; set; }
    public bool Extemporaneo { get; set; }
    /// <summary>Fundamento del recurso presentado por la persona.</summary>
    public string Motivo { get; set; } = "";
    /// <summary>Usuario que resolvio el recurso y su fundamento (obligatorio al resolver).</summary>
    public long? ResolutorId { get; set; }
    public string? Fundamento { get; set; }
    public DateTimeOffset? FechaResultado { get; set; }
}
