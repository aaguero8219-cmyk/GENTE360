namespace Gente360.Dominio.Notificaciones;

public class CursorNotificacion
{
    public long InstitucionId { get; set; }
    public long UltimaBitacoraId { get; set; }
    public DateOnly? FechaDigest { get; set; }
    public DateTimeOffset FechaActualizacion { get; set; }
}
