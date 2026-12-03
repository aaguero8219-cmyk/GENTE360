namespace Gente360.Dominio.Notificaciones;

public class EntregaNotificacion
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long NotificacionId { get; set; }
    public CanalEntrega Canal { get; set; }
    public EstadoEntrega Estado { get; set; }
    public int Intentos { get; set; }
    public string? UltimoError { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public DateTimeOffset? FechaEnvio { get; set; }
}
