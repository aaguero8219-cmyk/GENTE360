namespace Gente360.Dominio.Seguridad;

public class RolPermiso
{
    public long RolId { get; set; }
    public long PermisoId { get; set; }
    public long? InstitucionId { get; set; }
    public Rol? Rol { get; set; }
    public Permiso Permiso { get; set; } = null!;
}
