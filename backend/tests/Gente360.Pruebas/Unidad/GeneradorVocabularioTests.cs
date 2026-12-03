using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Gente360.Pruebas.Unidad;

/// <summary>
/// Fija el vocabulario de acciones (mitigacion de la spec 5.1): CADA clave de
/// <c>GeneradorEventos.MapaAccionTipos</c> debe ser una accion que algun nucleo del backend REALMENTE emite a la
/// bitacora. Si alguien renombra una accion de bitacora (p. ej. <c>atestado_verificado</c>) sin actualizar el mapa,
/// el generador dejaria de disparar esa notificacion EN SILENCIO; esta prueba lo convierte en un fallo de la suite.
/// Guarda ambos lados escaneando el codigo fuente (no reflexion): lee las claves del mapa del propio generador y
/// exige que cada una aparezca como literal en OTRO archivo del backend (el emisor). Robusta a espacios/formato.
/// </summary>
public sealed class GeneradorVocabularioTests
{
    private static string RaizBackendSrc([CallerFilePath] string? rutaFuente = null)
    {
        // Resolver desde la ruta del PROPIO archivo de prueba (fijada en compilacion, siempre dentro del repo),
        // con respaldo al directorio de salida. Asi no depende de donde se compile/ejecute (p. ej. --artifacts-path).
        foreach (var inicio in new[] { Path.GetDirectoryName(rutaFuente), AppContext.BaseDirectory })
            for (var d = string.IsNullOrEmpty(inicio) ? null : new DirectoryInfo(inicio); d is not null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "backend", "src")))
                    return Path.Combine(d.FullName, "backend", "src");
        throw new InvalidOperationException("No se hallo backend/src desde " + (rutaFuente ?? AppContext.BaseDirectory));
    }

    [Fact]
    public void Cada_accion_del_mapa_la_emite_algun_nucleo_del_backend()
    {
        var src = RaizBackendSrc();
        var generador = Path.Combine(src, "Gente360.Infraestructura", "Notificaciones", "GeneradorEventos.cs");
        Assert.True(File.Exists(generador), "No se hallo GeneradorEventos.cs en " + generador);
        var textoGenerador = File.ReadAllText(generador);

        // Claves del inicializador del diccionario: ["<accion>"] = [ ...tipos... ]  (el comentario "" dentro de @ es una comilla).
        var claves = Regex.Matches(textoGenerador, @"\[""(?<a>[a-z_]+)""\]\s*=\s*\[")
            .Select(m => m.Groups["a"].Value).Distinct().ToList();
        Assert.NotEmpty(claves);
        // Anclas: confirma que las claves se leyeron bien (si el formato del mapa cambiara y dejara de parsear, estas fallan).
        Assert.Contains("atestado_verificado", claves);
        Assert.DoesNotContain("atestado_alta", claves); // el alta NO notifica (regresion de la revision whole-branch)

        // Todo el codigo fuente del backend MENOS el propio generador: el emisor de la accion vive en otro archivo.
        var otrasFuentes = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(generador), StringComparison.OrdinalIgnoreCase))
            .Select(File.ReadAllText)
            .ToList();

        foreach (var accion in claves)
        {
            var literal = "\"" + accion + "\"";
            Assert.True(otrasFuentes.Any(t => t.Contains(literal, StringComparison.Ordinal)),
                $"La accion '{accion}' del mapa de GeneradorEventos no se emite como literal en ningun otro archivo del " +
                "backend: posible renombrado de la accion de bitacora sin actualizar el mapa (notificacion que dejaria de dispararse).");
        }
    }
}
