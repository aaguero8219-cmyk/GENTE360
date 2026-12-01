namespace Gente360.Dominio.Expediente.AccionesPersonal;

/// <summary>Paso de la cadena de una solicitud concreta (snapshot de la cadena al crearla).</summary>
public class AprobacionAccion
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long SolicitudId { get; set; }
    public int Orden { get; set; }
    public long AprobadorPersonaId { get; set; }
    public EstadoPasoAprobacion Estado { get; set; }
    public long? ResueltoPor { get; set; }
    public DateTimeOffset? Fecha { get; set; }
    public string? Motivo { get; set; }
}
