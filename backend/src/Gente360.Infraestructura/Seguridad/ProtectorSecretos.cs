using Microsoft.AspNetCore.DataProtection;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>Cifrado en reposo de secretos (p. ej. el secreto TOTP). Las llaves viven fuera del repo (key ring).</summary>
public interface IProtectorSecretos
{
    string Cifrar(string textoPlano);

    /// <summary>Texto plano, o null si el valor no es un cifrado valido (legado en claro, llave distinta, corrupto).</summary>
    string? Descifrar(string? cifrado);
}

public sealed class ProtectorSecretos(IDataProtectionProvider proveedor) : IProtectorSecretos
{
    public const string Proposito = "Gente360.Totp.v1";
    private readonly IDataProtector _p = proveedor.CreateProtector(Proposito);

    public string Cifrar(string textoPlano) => _p.Protect(textoPlano);

    public string? Descifrar(string? cifrado)
    {
        if (string.IsNullOrEmpty(cifrado)) return null;
        try { return _p.Unprotect(cifrado); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
        catch (FormatException) { return null; }
    }
}
