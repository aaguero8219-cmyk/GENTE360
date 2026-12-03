namespace Gente360.Dominio.Notificaciones;

public class SuscripcionPush
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long UsuarioId { get; set; }
    public string Endpoint { get; set; } = "";
    public string ClaveP256dh { get; set; } = "";
    public string ClaveAuth { get; set; } = "";
    public string? Agente { get; set; }
    public bool Activa { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
}
