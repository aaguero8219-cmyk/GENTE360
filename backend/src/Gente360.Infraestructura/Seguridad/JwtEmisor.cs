using Gente360.Dominio.Seguridad;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>Emite el JWT de acceso y el reto temporal de MFA (otra audiencia), y valida este ultimo.</summary>
public sealed class JwtEmisor(IOptions<JwtOpciones> opciones)
{
    private readonly JwtOpciones _o = opciones.Value;
    private static readonly JsonWebTokenHandler Manejador = new();

    public static SymmetricSecurityKey Clave(JwtOpciones o) => new(o.ClaveBytes());

    /// <summary>JWT de acceso: sub, institucion_id (solo si el usuario es de una institucion) roles ("role") y permisos efectivos. Requiere Roles.Rol.Permisos.Permiso cargados.</summary>
    public string Emitir(Usuario usuario)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = usuario.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["role"] = usuario.Roles.Select(r => r.Rol.Nombre).Distinct().ToArray(),
            // Solo para la UI (el servidor autoriza por su cuenta); admin = ["*"] para no inflar el token.
            ["permisos"] = PermisosEfectivos.De(usuario),
        };
        if (usuario.DebeCambiarClave) claims["debe_cambiar_clave"] = true;
        if (usuario.InstitucionId is { } inst)
            claims["institucion_id"] = inst.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Crear(claims, _o.Audiencia, _o.MinutosVigencia);
    }

    /// <summary>Reto MFA de corta vida (audiencia propia). Lleva sub e institucion_id para reanudar el flujo.</summary>
    public string EmitirReto(Usuario usuario)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = usuario.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["proposito"] = "mfa",
        };
        if (usuario.InstitucionId is { } inst)
            claims["institucion_id"] = inst.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Crear(claims, _o.AudienciaMfa, _o.MinutosVigenciaReto);
    }

    /// <summary>Valida un reto (firma, vigencia, emisor, audiencia MFA). Null si es invalido.</summary>
    public async Task<(long UsuarioId, long? InstitucionId)?> ValidarRetoAsync(string? reto)
    {
        if (string.IsNullOrWhiteSpace(reto)) return null;
        var resultado = await Manejador.ValidateTokenAsync(reto, new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = _o.Emisor,
            ValidateAudience = true, ValidAudience = _o.AudienciaMfa,
            ValidateIssuerSigningKey = true, IssuerSigningKey = Clave(_o),
            ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        });
        if (!resultado.IsValid) return null;
        var c = resultado.ClaimsIdentity;
        if (c.FindFirst("proposito")?.Value != "mfa") return null;
        if (!long.TryParse(c.FindFirst("sub")?.Value, out var uid)) return null;
        long? inst = null;
        if (c.FindFirst("institucion_id")?.Value is { } s)
        {
            if (!long.TryParse(s, out var i)) return null;
            inst = i;
        }
        return (uid, inst);
    }

    private string Crear(Dictionary<string, object> claims, string audiencia, int minutos) =>
        Manejador.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _o.Emisor,
            Audience = audiencia,
            IssuedAt = DateTime.UtcNow,
            NotBefore = DateTime.UtcNow,
            Expires = DateTime.UtcNow.AddMinutes(minutos),
            Claims = claims,
            SigningCredentials = new SigningCredentials(Clave(_o), SecurityAlgorithms.HmacSha256),
        });
}
