namespace Gente360.Dominio.Carrera;

/// <summary>
/// Juicio de afinidad con el puesto escrito por el analista (o el resolutor) para un atestado de una solicitud de carrera (Inc 27, T19; HU-CAR-11).
/// Persiste el criterio con su fundamento para que la compuerta de aprobacion del servidor pueda evaluarlo (el POST del estudio es sin estado).
/// Una fila por (solicitud, atestado); se reemplaza al volver a juzgar.
/// </summary>
public class JuicioAfinidadCarrera
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long SolicitudId { get; set; }
    /// <summary>"GradoAcademico" o "Capacitacion".</summary>
    public string AtestadoTipo { get; set; } = "";
    public long AtestadoId { get; set; }
    public bool? Afin { get; set; }
    public string Fundamento { get; set; } = "";
    /// <summary>Usuario que emitio el juicio.</summary>
    public long UsuarioId { get; set; }
    public DateTimeOffset Fecha { get; set; }
}
