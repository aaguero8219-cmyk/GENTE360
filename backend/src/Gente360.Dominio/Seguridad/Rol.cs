namespace Gente360.Dominio.Seguridad;

/// <summary>Rol de una institucion (InstitucionId) o global de plataforma (InstitucionId null).</summary>
public class Rol
{
    public long Id { get; set; }
    public long? InstitucionId { get; set; }
    public string Nombre { get; set; } = "";
    /// <summary>Administrador de la institucion: bypass de permisos dentro de su institucion.</summary>
    public bool EsAdmin { get; set; }
    /// <summary>Rol desactivado: no se puede asignar a nuevos usuarios.</summary>
    public bool Activo { get; set; } = true;
    public List<RolPermiso> Permisos { get; set; } = [];
}
