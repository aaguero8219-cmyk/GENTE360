namespace Gente360.Dominio.Documentos;

/// <summary>
/// Documento del expediente. En la base SOLO viven los metadatos, la huella SHA-256 y la referencia opaca al objeto;
/// el contenido se guarda fuera (IAlmacenObjetos). Sin firma, versionado ni QR (Incremento 2).
/// </summary>
public class Documento
{
    public long Id { get; set; }
    public long InstitucionId { get; set; }
    public long PersonaId { get; set; }
    public long TipoDocumentalId { get; set; }
    public string Nombre { get; set; } = "";
    /// <summary>SHA-256 del contenido, hex en minusculas (64 caracteres).</summary>
    public string HuellaSha256 { get; set; } = "";
    /// <summary>Referencia opaca devuelta por IAlmacenObjetos.Guardar.</summary>
    public string ReferenciaObjeto { get; set; } = "";
    public long TamanoBytes { get; set; }
    public string Confidencialidad { get; set; } = NivelConfidencialidad.Normal;
    public long? CreadoPor { get; set; }
    public DateTimeOffset Fecha { get; set; }
    /// <summary>Amarre opcional a una fila del expediente (p. ej. "capacitaciones"); ambos o ninguno.</summary>
    public string? EntidadTipo { get; set; }
    public long? EntidadId { get; set; }
}

public static class NivelConfidencialidad
{
    public const string Normal = "normal";
    public const string Confidencial = "confidencial";
    public const string Reservado = "reservado";

    public static readonly IReadOnlyList<string> Validos = [Normal, Confidencial, Reservado];
}
