using System.Text;

namespace Gente360.Dominio.Clasificacion;

/// <summary>
/// Lector CSV puro (RFC 4180): campos entre comillas dobles, comas y saltos de linea embebidos, comillas
/// escapadas (<c>""</c>) y fines de linea CRLF/LF/CR. Sin I/O: recibe el texto y devuelve filas de celdas.
/// </summary>
public static class LectorCsv
{
    public static IEnumerable<string[]> Leer(string texto)
    {
        if (texto.Length > 0 && texto[0] == '\uFEFF') texto = texto[1..]; // BOM
        var celdas = new List<string>();
        var sb = new StringBuilder();
        var entrecomillado = false;
        var hayContenido = false; // la fila actual tiene al menos un caracter o separador
        for (var i = 0; i < texto.Length; i++)
        {
            var ch = texto[i];
            if (entrecomillado)
            {
                if (ch == '"')
                {
                    if (i + 1 < texto.Length && texto[i + 1] == '"') { sb.Append('"'); i++; }
                    else entrecomillado = false;
                }
                else sb.Append(ch);
                continue;
            }
            switch (ch)
            {
                case '"': entrecomillado = true; hayContenido = true; break;
                case ',': celdas.Add(sb.ToString()); sb.Clear(); hayContenido = true; break;
                case '\r':
                case '\n':
                    if (ch == '\r' && i + 1 < texto.Length && texto[i + 1] == '\n') i++;
                    if (hayContenido) { celdas.Add(sb.ToString()); yield return celdas.ToArray(); }
                    celdas.Clear(); sb.Clear(); hayContenido = false;
                    break;
                default: sb.Append(ch); hayContenido = true; break;
            }
        }
        if (hayContenido) { celdas.Add(sb.ToString()); yield return celdas.ToArray(); }
    }
}
