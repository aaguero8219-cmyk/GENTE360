using OtpNet;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>TOTP (RFC 6238, SHA-1, 6 digitos, 30 s) con secreto en base32.</summary>
public static class TotpServicio
{
    public static string NuevoSecreto() => Base32Encoding.ToString(KeyGeneration.GenerateRandomKey(20));

    /// <summary>URI otpauth:// (para QR o entrada manual en la app autenticadora). El label y el emisor se codifican.</summary>
    public static string UriProvisionamiento(string secretoBase32, string correo, string emisor = "Gente360")
    {
        var e = Uri.EscapeDataString(emisor);
        return $"otpauth://totp/{e}:{Uri.EscapeDataString(correo)}?secret={secretoBase32}&issuer={e}&digits=6&period=30";
    }

    /// <summary>Codigo vigente para el secreto (o para <paramref name="ahora"/>).</summary>
    public static string Generar(string secretoBase32, DateTime? ahora = null) =>
        Crear(secretoBase32).ComputeTotp(ahora ?? DateTime.UtcNow);

    /// <summary>
    /// Verifica con tolerancia de un paso (30 s) hacia atras y hacia adelante. False ante cualquier entrada invalida
    /// o si el time-step del codigo es &lt;= <paramref name="ultimoStep"/> (replay). <paramref name="stepUsado"/> es el step aceptado.
    /// </summary>
    public static bool Verificar(string? secretoBase32, string? codigo, long? ultimoStep, out long stepUsado)
    {
        stepUsado = 0;
        if (string.IsNullOrWhiteSpace(secretoBase32) || string.IsNullOrWhiteSpace(codigo)) return false;
        var limpio = codigo.Trim();
        if (limpio.Length != 6 || !limpio.All(char.IsAsciiDigit)) return false;
        try
        {
            if (!Crear(secretoBase32).VerifyTotp(limpio, out var step, new VerificationWindow(previous: 1, future: 1)))
                return false;
            if (ultimoStep is { } ultimo && step <= ultimo) return false;
            stepUsado = step;
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    private static Totp Crear(string secretoBase32) => new(Base32Encoding.ToBytes(secretoBase32));
}
