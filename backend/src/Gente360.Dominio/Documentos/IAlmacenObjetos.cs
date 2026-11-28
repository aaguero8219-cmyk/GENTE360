namespace Gente360.Dominio.Documentos;

/// <summary>
/// Almacen de objetos binarios, fuera de la base de datos. La implementacion local es solo para desarrollo;
/// la interfaz queda lista para S3 / Azure Blob.
/// </summary>
public interface IAlmacenObjetos
{
    /// <summary>Guarda el contenido y devuelve una referencia opaca (el nombre es solo informativo, no determina la ubicacion).</summary>
    Task<string> GuardarAsync(Stream contenido, string nombre, CancellationToken ct = default);

    /// <summary>Abre el objeto referenciado. Referencia invalida o inexistente: FileNotFoundException.</summary>
    Task<Stream> AbrirAsync(string referencia, CancellationToken ct = default);
}
