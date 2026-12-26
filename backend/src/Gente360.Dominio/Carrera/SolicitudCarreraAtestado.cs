namespace Gente360.Dominio.Carrera;

/// <summary>
/// Atestado elegido por la persona en una solicitud de carrera (Inc 27, T16-R2). Hija de <see cref="SolicitudCarrera"/>; solo insercion
/// (se escribe en la misma transaccion que la solicitud y el estudio la lee). Unica por (solicitud, tipo, atestado).
/// </summary>
public class SolicitudCarreraAtestado
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long SolicitudId { get; set; }
    /// <summary>"GradoAcademico" o "Capacitacion".</summary>
    public string AtestadoTipo { get; set; } = "";
    public long AtestadoId { get; set; }
}
