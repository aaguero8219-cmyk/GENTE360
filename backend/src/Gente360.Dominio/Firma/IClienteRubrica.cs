namespace Gente360.Dominio.Firma;

/// <summary>Caja sugerida del sello visible (pagina desde 1; medidas como las entiende RUBRICA).</summary>
public sealed record PosicionSello(int Pagina, double X, double Y, double Ancho, double Alto);

/// <summary>Datos del paquete a crear. Los firmantes van por cedula.</summary>
public sealed record DatosPaquete(string Titulo, string ReferenciaExterna, IReadOnlyList<string> Firmantes,
    string UrlRetorno, DateOnly? FechaLimite, PosicionSello? Posicion);

/// <summary>Respuesta de crear: codigo del paquete y URL a la que llevar al firmante.</summary>
public sealed record PaqueteCreado(string Codigo, string UrlFirma);

/// <summary>Un documento del paquete segun RUBRICA (Sha256 es la huella de la version vigente).</summary>
public sealed record DocEstado(int Orden, string Estado, string? Sha256, string? NombreArchivo, string? MotivoRechazo);

public sealed record EstadoPaqueteRubrica(string Estado, IReadOnlyList<DocEstado> Documentos);

/// <summary>Cliente de la API de integracion de RUBRICA (/api/integracion).</summary>
public interface IClienteRubrica
{
    Task<PaqueteCreado> CrearPaqueteAsync(byte[] pdf, string nombreArchivo, DatosPaquete datos, CancellationToken ct);
    Task<EstadoPaqueteRubrica> ObtenerEstadoAsync(string codigo, CancellationToken ct);
    Task<byte[]> DescargarDocumentoAsync(string codigo, int orden, CancellationToken ct);
    Task CancelarAsync(string codigo, CancellationToken ct);
}
