using Gente360.Dominio.Documentos;
using Microsoft.Extensions.Configuration;

namespace Gente360.Infraestructura.Documentos;

/// <summary>
/// Almacen en disco para DESARROLLO (nunca produccion). Carpeta: Almacen:Ruta o, por defecto, una ruta absoluta
/// bajo LocalApplicationData (anclada: no depende del directorio de trabajo; fuera del repo). La referencia es
/// "aaaa/mm/guid": no incluye nada que controle el cliente, y Abrir exige ese formato (sin ../ ni rutas absolutas).
/// </summary>
public sealed class AlmacenObjetosLocal : IAlmacenObjetos
{
    private readonly string _raiz;

    public AlmacenObjetosLocal(IConfiguration config) : this(config["Almacen:Ruta"]) { }

    /// <summary>Fabrica para la semilla (consola, sin configuracion): ruta explicita o la ruta por defecto.</summary>
    public static AlmacenObjetosLocal EnRuta(string? ruta) => new(ruta);

    private AlmacenObjetosLocal(string? ruta)
    {
        if (string.IsNullOrWhiteSpace(ruta))
        {
            var baseLocal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(baseLocal))
                throw new InvalidOperationException("No se pudo determinar la carpeta del almac\u00e9n: defina Almacen:Ruta.");
            ruta = Path.Combine(baseLocal, "Gente360", "almacen");
        }
        _raiz = Path.GetFullPath(ruta); // absoluta: se ancla una sola vez, al arrancar
    }

    public async Task<string> GuardarAsync(Stream contenido, string nombre, CancellationToken ct = default)
    {
        var ahora = DateTime.UtcNow;
        var referencia = $"{ahora:yyyy}/{ahora:MM}/{Guid.NewGuid():N}";
        var destino = Resolver(referencia);
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        try
        {
            await using var salida = new FileStream(destino, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await contenido.CopyToAsync(salida, ct);
        }
        catch
        {
            try { File.Delete(destino); } catch (IOException) { } // no dejar un archivo parcial
            throw;
        }
        return referencia;
    }

    public Task<Stream> AbrirAsync(string referencia, CancellationToken ct = default)
    {
        var ruta = Resolver(referencia);
        if (!File.Exists(ruta)) throw new FileNotFoundException("Objeto inexistente.", referencia);
        return Task.FromResult<Stream>(new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true));
    }

    private string Resolver(string referencia)
    {
        var partes = referencia.Split('/');
        if (partes.Length != 3 || partes[0].Length != 4 || partes[1].Length != 2 || partes[2].Length != 32
            || !partes.All(p => p.All(char.IsAsciiLetterOrDigit)))
            throw new FileNotFoundException("Referencia invalida.", referencia);
        return Path.Combine(_raiz, partes[0], partes[1], partes[2]);
    }
}
