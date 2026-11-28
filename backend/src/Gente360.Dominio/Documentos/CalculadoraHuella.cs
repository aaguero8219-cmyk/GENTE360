using System.Security.Cryptography;

namespace Gente360.Dominio.Documentos;

public static class CalculadoraHuella
{
    /// <summary>SHA-256 del contenido, en hexadecimal minusculas. Lee el stream desde su posicion actual hasta el final.</summary>
    public static string Sha256(Stream contenido)
    {
        ArgumentNullException.ThrowIfNull(contenido);
        return Convert.ToHexStringLower(SHA256.HashData(contenido));
    }

    public static async Task<string> Sha256Async(Stream contenido, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contenido);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(contenido, ct));
    }
}
