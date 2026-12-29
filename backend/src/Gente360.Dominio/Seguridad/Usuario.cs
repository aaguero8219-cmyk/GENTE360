namespace Gente360.Dominio.Seguridad;

/// <summary>
/// Usuario con credencial local. InstitucionId null = administrador de plataforma.
/// MFA TOTP opcional: TotpSecret (base32) y MfaHabilitado.
/// </summary>
public class Usuario
{
    public long Id { get; set; }
    public long? InstitucionId { get; set; }
    private string _correo = "";
    /// <summary>Siempre en minusculas (invariantes): "Ana@x" y "ana@x" son la misma cuenta.</summary>
    public string Correo { get => _correo; set => _correo = (value ?? "").Trim().ToLowerInvariant(); }
    public string Nombre { get; set; } = "";
    public string ContrasenaHash { get; set; } = "";
    public bool Activo { get; set; } = true;
    /// <summary>Secreto TOTP CIFRADO (IProtectorSecretos); jamas el base32 en claro.</summary>
    public string? TotpSecret { get; set; }
    /// <summary>Persona (expediente) a la que esta ligada la cuenta; null = sin ligar. Determina su alcance por poblacion (RF-SEG-02).</summary>
    public long? PersonaId { get; set; }
    /// <summary>
    /// Persona cuyo vinculo confirmo una custodia de planilla (Inc 33.2, R11). Mi planilla (/planillas/mi-planilla) exige PersonaId no nulo e igual a
    /// este valor. Nace en null al insertar, y cambiar persona_id, restablecer la clave (debe_cambiar_clave pasa a true) o
    /// reactivar la cuenta lo deja en null (trigger usuario_vinculo_sin_confirmar): falla cerrada.
    /// </summary>
    public long? PersonaConfirmadaId { get; set; }
    public bool MfaHabilitado { get; set; }
    /// <summary>Clave temporal: el usuario debe cambiarla antes de operar (claim debe_cambiar_clave).</summary>
    public bool DebeCambiarClave { get; set; }
    /// <summary>Ultimo time-step TOTP aceptado: un codigo con step menor o igual se rechaza (anti-replay).</summary>
    public long? TotpUltimoStep { get; set; }
    public List<UsuarioRol> Roles { get; set; } = [];
    /// <summary>
    /// Confirmaciones de custodia para recursos reservados (RecursosReservados). Debe cargarse (Include) donde se autoriza;
    /// si no se carga queda vacia y los reservados se deniegan (falla cerrada).
    /// </summary>
    public List<AccesoReservado> AccesosReservados { get; set; } = [];
    /// <summary>
    /// Custodias VIGENTES de recursos reservados (se cargan filtradas por retirado_en null con IncluirAutorizacion()).
    /// Quien custodia un recurso nunca tiene acceso efectivo a el (AutorizacionServicio.PuedeReservado).
    /// null = no se cargo: los recursos reservados se deniegan (falla cerrada), asi un cargador que olvide
    /// IncluirAutorizacion() rompe el acceso de forma visible en vez de apagar esta defensa en silencio.
    /// </summary>
    public List<CustodioAcceso>? CustodiasAcceso { get; set; }
}
