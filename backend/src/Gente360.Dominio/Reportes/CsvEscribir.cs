using System.Globalization;
using System.Text;

namespace Gente360.Dominio.Reportes;

/// <summary>Escritura CSV pura (RFC 4180) con BOM UTF-8 para que Excel respete los acentos.</summary>
public static class CsvEscribir
{
    private const string Bom = "\uFEFF";
    private const string Crlf = "\r\n";

    private static readonly char[] Especiales = { ',', '"', '\r', '\n' };

    /// <summary>
    /// Escapa un campo: neutraliza formulas (prefijo ') salvo numeros legitimos y, si contiene coma,
    /// comillas o saltos de linea, lo cita y duplica las comillas.
    /// </summary>
    public static string Campo(string? valor)
    {
        if (string.IsNullOrEmpty(valor)) return "";
        if (ParecerFormula(valor)) valor = "'" + valor;
        if (valor.IndexOfAny(Especiales) < 0) return valor;
        return "\"" + valor.Replace("\"", "\"\"") + "\"";
    }

    private static bool ParecerFormula(string valor)
    {
        var c0 = valor[0];
        if (c0 is '=' or '@' or '\t' or '\r') return true;
        if (c0 is '+' or '-')
            return !decimal.TryParse(valor, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
        return false;
    }

    /// <summary>Genera el CSV completo: BOM, encabezados y filas; cada linea (incluida la ultima) termina en CRLF.</summary>
    public static string Generar(IEnumerable<string> encabezados, IEnumerable<IReadOnlyList<string>> filas)
    {
        var sb = new StringBuilder(Bom);
        sb.Append(string.Join(",", encabezados.Select(Campo))).Append(Crlf);
        foreach (var fila in filas)
            sb.Append(string.Join(",", fila.Select(Campo))).Append(Crlf);
        return sb.ToString();
    }
}
