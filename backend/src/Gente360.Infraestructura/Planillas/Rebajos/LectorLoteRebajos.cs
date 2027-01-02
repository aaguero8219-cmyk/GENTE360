using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace Gente360.Infraestructura.Planillas.Rebajos;

/// <summary>
/// Lee el archivo de un lote de rebajas (CSV UTF-8 con ";" o primera hoja de un XLSX) con los encabezados de la plantilla. Solo
/// separa celdas en texto: la validacion de cada fila (persona, concepto, forma, montos, fechas) la hace quien lo usa. Los
/// numeros y fechas de Excel se devuelven con punto decimal y formato yyyy-MM-dd.
/// </summary>
public static class LectorLoteRebajos
{
    public const int MaxFilas = 5000;
    public const int MaxBytes = 5 * 1024 * 1024;

    public static readonly string[] Encabezados =
    [
        "identificacion", "concepto", "forma", "monto", "tasa", "saldo_inicial", "beneficiario_nombre", "beneficiario_identificacion",
        "referencia", "recibido_en", "vigente_desde", "vigente_hasta",
    ];

    /// <summary>Fila de datos; <paramref name="Numero"/> es el numero de fila del archivo (el encabezado es la 1).</summary>
    public sealed record FilaLeida(int Numero, IReadOnlyDictionary<string, string> Celdas)
    {
        public string this[string columna] => Celdas.GetValueOrDefault(columna, "");
    }

    public enum Falla { Ninguna, FormatoNoSoportado, ArchivoMuyGrande, EncabezadosInvalidos, ArchivoIlegible }

    public sealed record Resultado(Falla Falla, IReadOnlyList<FilaLeida> Filas)
    {
        public static Resultado Error(Falla f) => new(f, []);
    }

    /// <summary>Plantilla vacia: solo los encabezados, UTF-8 con BOM para que Excel respete los acentos.</summary>
    public static byte[] Plantilla() => new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(string.Join(';', Encabezados) + "\r\n")).ToArray();

    public static Resultado Leer(byte[] contenido, string nombre)
    {
        if (contenido.Length > MaxBytes) return Resultado.Error(Falla.ArchivoMuyGrande);
        var extension = Path.GetExtension(nombre ?? "").ToLowerInvariant();
        var esZip = contenido.Length > 3 && contenido[0] == 0x50 && contenido[1] == 0x4B;
        if (extension == ".xlsx" || (extension != ".csv" && esZip)) return LeerXlsx(contenido);
        if (extension is ".csv" or ".txt" or "") return LeerCsv(contenido);
        return Resultado.Error(Falla.FormatoNoSoportado);
    }

    private static Resultado LeerCsv(byte[] contenido)
    {
        string texto;
        try { texto = new UTF8Encoding(false, true).GetString(contenido).TrimStart('\uFEFF'); }
        catch (ArgumentException)
        {
            // Excel en Windows guarda el CSV en Windows-1252.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            texto = Encoding.GetEncoding(1252).GetString(contenido);
        }

        var registros = DividirCsv(texto);
        if (registros.Count == 0) return Resultado.Error(Falla.EncabezadosInvalidos);
        var columnas = IndiceEncabezados(registros[0]);
        if (columnas is null) return Resultado.Error(Falla.EncabezadosInvalidos);

        var filas = new List<FilaLeida>();
        for (var i = 1; i < registros.Count; i++)
        {
            var r = registros[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            if (filas.Count >= MaxFilas) return Resultado.Error(Falla.ArchivoMuyGrande);
            filas.Add(new FilaLeida(i + 1, columnas.ToDictionary(c => c.Key, c => c.Value < r.Count ? r[c.Value].Trim() : "")));
        }
        return new Resultado(Falla.Ninguna, filas);
    }

    private static Resultado LeerXlsx(byte[] contenido)
    {
        try
        {
            using var ms = new MemoryStream(contenido);
            using var libro = new XLWorkbook(ms);
            var hoja = libro.Worksheets.FirstOrDefault();
            if (hoja is null) return Resultado.Error(Falla.EncabezadosInvalidos);
            var ultimaFila = hoja.LastRowUsed()?.RowNumber() ?? 0;
            var ultimaColumna = Math.Max(hoja.LastColumnUsed()?.ColumnNumber() ?? 0, Encabezados.Length);
            if (ultimaFila == 0) return Resultado.Error(Falla.EncabezadosInvalidos);
            var encabezado = Enumerable.Range(1, ultimaColumna).Select(c => Texto(hoja.Cell(1, c))).ToList();
            var columnas = IndiceEncabezados(encabezado);
            if (columnas is null) return Resultado.Error(Falla.EncabezadosInvalidos);

            var filas = new List<FilaLeida>();
            for (var f = 2; f <= ultimaFila; f++)
            {
                var celdas = columnas.ToDictionary(c => c.Key, c => Texto(hoja.Cell(f, c.Value + 1)));
                if (celdas.Values.All(string.IsNullOrWhiteSpace)) continue;
                if (filas.Count >= MaxFilas) return Resultado.Error(Falla.ArchivoMuyGrande);
                filas.Add(new FilaLeida(f, celdas));
            }
            return new Resultado(Falla.Ninguna, filas);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // ClosedXML lanza tipos muy variados con archivos que no son Office (FileFormatException, NullReference, ...).
            return Resultado.Error(Falla.ArchivoIlegible);
        }
    }

    private static string Texto(IXLCell c)
    {
        if (c.IsEmpty()) return "";
        return c.DataType switch
        {
            XLDataType.DateTime => c.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            XLDataType.Number => Numero(c.GetDouble()),
            _ => c.GetString().Trim(),
        };
    }

    /// <summary>Numero de Excel como texto con punto; fuera del rango de decimal queda un texto que la validacion rechaza (monto_invalido).</summary>
    private static string Numero(double d) =>
        Math.Abs(d) < 7.9e27 && !double.IsNaN(d) ? ((decimal)d).ToString(CultureInfo.InvariantCulture) : "fuera_de_rango";

    /// <summary>Posicion (base 0) de cada columna de la plantilla; null si falta alguna.</summary>
    private static Dictionary<string, int>? IndiceEncabezados(IReadOnlyList<string> fila)
    {
        var nombres = fila.Select(x => x.Trim().TrimStart('\uFEFF').ToLowerInvariant()).ToList();
        var indice = new Dictionary<string, int>();
        foreach (var e in Encabezados)
        {
            var i = nombres.IndexOf(e);
            if (i < 0) return null;
            indice[e] = i;
        }
        return indice;
    }

    /// <summary>CSV con ";" y comillas dobles (una comilla doble dentro del campo se escribe dos veces).</summary>
    private static List<List<string>> DividirCsv(string texto)
    {
        var registros = new List<List<string>>();
        var fila = new List<string>();
        var campo = new StringBuilder();
        var comillas = false;
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (comillas)
            {
                if (c == '"' && i + 1 < texto.Length && texto[i + 1] == '"') { campo.Append('"'); i++; }
                else if (c == '"') comillas = false;
                else campo.Append(c);
            }
            else if (c == '"') comillas = true;
            else if (c == ';') { fila.Add(campo.ToString()); campo.Clear(); }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < texto.Length && texto[i + 1] == '\n') i++;
                fila.Add(campo.ToString());
                campo.Clear();
                registros.Add(fila);
                fila = [];
            }
            else campo.Append(c);
        }
        if (campo.Length > 0 || fila.Count > 0)
        {
            fila.Add(campo.ToString());
            registros.Add(fila);
        }
        return registros;
    }
}
