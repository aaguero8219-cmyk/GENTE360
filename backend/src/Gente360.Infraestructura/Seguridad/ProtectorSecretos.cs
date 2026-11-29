using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>Cifrado en reposo de secretos (p. ej. el secreto TOTP). Las llaves viven fuera del repo (key ring).</summary>
public interface IProtectorSecretos
{
    string Cifrar(string textoPlano);

    /// <summary>Texto plano, o null si el valor no es un cifrado valido (legado en claro, llave distinta, corrupto).</summary>
    string? Descifrar(string? cifrado);
}

public sealed class ProtectorSecretos(IDataProtectionProvider proveedor, ILogger<ProtectorSecretos> log) : IProtectorSecretos
{
    public const string Proposito = "Gente360.Totp.v1";
    private readonly IDataProtector _p = proveedor.CreateProtector(Proposito);

    public string Cifrar(string textoPlano) => _p.Protect(textoPlano);

    public string? Descifrar(string? cifrado)
    {
        if (string.IsNullOrEmpty(cifrado)) return null;
        try { return _p.Unprotect(cifrado); }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException)
        {
            // Senal operativa sin material secreto: ni el cifrado ni el detalle de la excepcion.
            log.LogWarning("Fallo al descifrar un secreto (posible perdida/rotacion del key ring).");
            return null;
        }
    }
}
