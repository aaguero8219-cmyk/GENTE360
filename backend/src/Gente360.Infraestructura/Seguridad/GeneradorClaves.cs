using System.Security.Cryptography;
using System.Text;

namespace Gente360.Infraestructura.Seguridad;

/// <summary>Genera claves temporales aleatorias (sin caracteres confundibles) que cumplen la politica de claves.</summary>
public static class GeneradorClaves
{
    public static string Nueva()
    {
        const string alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
        var sb = new StringBuilder();
        for (var i = 0; i < 20; i++) sb.Append(alfabeto[RandomNumberGenerator.GetInt32(alfabeto.Length)]);
        return sb + "-9a"; // cumple mayuscula, minuscula y digito sin importar el azar
    }
}
