namespace Gente360.Dominio.Seguridad;

/// <summary>
/// Usuario con credencial local. InstitucionId null = administrador de plataforma.
/// (Los campos de MFA los agrega la Tarea 5.)
/// </summary>
public class Usuario
{
    public long Id { get; set; }
    public long? InstitucionId { get; set; }
    public string Correo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string ContrasenaHash { get; set; } = "";
    public bool Activo { get; set; } = true;
    public List<UsuarioRol> Roles { get; set; } = [];
}
