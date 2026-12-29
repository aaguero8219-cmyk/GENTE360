using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>Cifrado en reposo de las cuentas de pago. Proposito propio: una llave del doble factor no descifra cuentas ni al reves.</summary>
public interface IProtectorCuentas
{
    string Cifrar(string iban);

    /// <summary>El IBAN, o null si no se puede descifrar (llaves perdidas o valor corrupto).</summary>
    string? Descifrar(string cifrado);
}

public sealed class ProtectorCuentas(IDataProtectionProvider proveedor, ILogger<ProtectorCuentas> log) : IProtectorCuentas
{
    public const string Proposito = "Gente360.CuentaPago.v1";
    private readonly IDataProtector _p = proveedor.CreateProtector(Proposito);

    public string Cifrar(string iban) => _p.Protect(iban);

    public string? Descifrar(string cifrado)
    {
        try { return _p.Unprotect(cifrado); }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException)
        {
            log.LogWarning("Fallo al descifrar una cuenta de pago (posible perdida o rotacion de las llaves).");
            return null;
        }
    }
}
