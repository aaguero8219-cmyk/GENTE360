using System.Text.Json;

namespace Gente360.Dominio.Instituciones;

/// <summary>
/// Lectura y edicion de la lista de modulos de una institucion (columna modulos, arreglo JSON de claves en minuscula).
/// Las claves se comparan tal cual (ordinal, sensible a mayusculas), como se guardan hoy ("expediente", "personas", ...).
/// Un JSON invalido, nulo o que no sea arreglo equivale a "ningun modulo": nunca lanza.
/// </summary>
public static class ModulosInstitucion
{
    /// <summary>Clave del modulo de planillas: solo la plataforma la activa o desactiva.</summary>
    public const string Planillas = "planillas";

    /// <summary>Claves (cadenas) del arreglo; cualquier otro elemento se ignora. JSON invalido o no arreglo = vacio.</summary>
    public static IReadOnlyList<string> Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            return doc.RootElement.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static bool Activo(string? json, string clave) => Leer(json).Contains(clave, StringComparer.Ordinal);

    /// <summary>Lista con la clave agregada (sin duplicar) o quitada, conservando el resto en su orden.</summary>
    public static string Con(string? json, string clave, bool activo)
    {
        var lista = Leer(json).Where(m => !string.Equals(m, clave, StringComparison.Ordinal)).ToList();
        if (activo) lista.Add(clave);
        return JsonSerializer.Serialize(lista);
    }
}
