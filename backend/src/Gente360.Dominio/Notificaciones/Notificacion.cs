namespace Gente360.Dominio.Notificaciones;

public class Notificacion
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long UsuarioId { get; set; }
    public string Tipo { get; set; } = "";
    public SeveridadNotificacion Severidad { get; set; }
    public string Titulo { get; set; } = "";
    public string Cuerpo { get; set; } = "";
    public string Ruta { get; set; } = "";
    public string? EntidadTipo { get; set; }
    public string? EntidadId { get; set; }
    public string ClaveDedup { get; set; } = "";
    public bool Leida { get; set; }
    public DateTimeOffset FechaCreacion { get; set; }
    public DateTimeOffset? FechaLeida { get; set; }
}
