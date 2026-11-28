namespace Gente360.Dominio.Seguridad;

/// <summary>
/// Usuario con credencial local. InstitucionId null = administrador de plataforma.
/// MFA TOTP opcional: TotpSecret (base32) y MfaHabilitado.
/// </summary>
public class Usuario
{
    public long Id { get; set; }
    public long? InstitucionId { get; set; }
    public string Correo { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string ContrasenaHash { get; set; } = "";
    public bool Activo { get; set; } = true;
    public string? TotpSecret { get; set; }
    public bool MfaHabilitado { get; set; }
    public List<UsuarioRol> Roles { get; set; } = [];
}
