using System.Text.RegularExpressions;

namespace Gente360.Dominio.Planillas.Insumos;

/// <summary>Cuenta IBAN de Costa Rica: CR + 20 digitos, con digitos de control (modulo 97).</summary>
public static partial class Iban
{
    [GeneratedRegex(@"^CR[0-9]{20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Formato();

    /// <summary>Sin espacios ni guiones y en mayusculas.</summary>
    public static string Normalizar(string? texto) =>
        new string((texto ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();

    /// <summary>Valida un IBAN ya normalizado.</summary>
    public static bool EsValido(string iban)
    {
        if (!Formato().IsMatch(iban)) return false;
        // C = 12 y R = 27: los cuatro primeros caracteres pasan al final y el numero debe dar 1 en modulo 97.
        var resto = 0;
        foreach (var c in iban[4..] + "1227" + iban[2..4]) resto = (resto * 10 + (c - '0')) % 97;
        return resto == 1;
    }
}
