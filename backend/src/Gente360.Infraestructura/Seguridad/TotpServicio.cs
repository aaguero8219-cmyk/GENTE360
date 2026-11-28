using OtpNet;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>TOTP (RFC 6238, SHA-1, 6 digitos, 30 s) con secreto en base32.</summary>
public static class TotpServicio
{
    public static string NuevoSecreto() => Base32Encoding.ToString(KeyGeneration.GenerateRandomKey(20));

    /// <summary>Codigo vigente para el secreto (o para <paramref name="ahora"/>).</summary>
    public static string Generar(string secretoBase32, DateTime? ahora = null) =>
        Crear(secretoBase32).ComputeTotp(ahora ?? DateTime.UtcNow);

    /// <summary>Verifica con tolerancia de un paso (30 s) hacia atras y hacia adelante. False ante cualquier entrada invalida.</summary>
    public static bool Verificar(string? secretoBase32, string? codigo)
    {
        if (string.IsNullOrWhiteSpace(secretoBase32) || string.IsNullOrWhiteSpace(codigo)) return false;
        var limpio = codigo.Trim();
        if (limpio.Length != 6 || !limpio.All(char.IsAsciiDigit)) return false;
        try
        {
            return Crear(secretoBase32).VerifyTotp(limpio, out _, new VerificationWindow(previous: 1, future: 1));
        }
        catch (ArgumentException) { return false; }
    }

    private static Totp Crear(string secretoBase32) => new(Base32Encoding.ToBytes(secretoBase32));
}
