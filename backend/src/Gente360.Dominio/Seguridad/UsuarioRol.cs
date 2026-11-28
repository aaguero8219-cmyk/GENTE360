namespace Gente360.Dominio.Seguridad;

public class UsuarioRol
{
    public long UsuarioId { get; set; }
    public long RolId { get; set; }
    public long? InstitucionId { get; set; }
    public Usuario? Usuario { get; set; }
    public Rol Rol { get; set; } = null!;
}
