using System.Text;

namespace Gente360.Dominio.Reportes;

/// <summary>Escritura CSV pura (RFC 4180) con BOM UTF-8 para que Excel respete los acentos.</summary>
public static class CsvEscribir
{
    private const string Bom = "\uFEFF";
    private const string Crlf = "\r\n";

    /// <summary>Escapa un campo: si contiene coma, comillas o saltos de linea lo cita y duplica las comillas.</summary>
    public static string Campo(string? valor)
    {
        if (string.IsNullOrEmpty(valor)) return "";
        if (valor.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return valor;
        return "\"" + valor.Replace("\"", "\"\"") + "\"";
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
