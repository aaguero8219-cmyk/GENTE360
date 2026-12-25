namespace Gente360.Dominio.ManualPuestos;

/// <summary>Un campo modificado de una version del Manual de Puestos.</summary>
public sealed record CambioHistorialPdf(string Campo, string? ValorAnterior, string? ValorNuevo);

/// <summary>Datos del reporte de una version consolidada del historial del Manual de Puestos.</summary>
public sealed record HistorialManualPdfDatos(
    string CodigoClase, string NombreClase, int Numero, DateTimeOffset Fecha, string Usuario, string Accion,
    IReadOnlyList<CambioHistorialPdf> Cambios);

/// <summary>Genera el PDF del historial de una version del Manual de Puestos (RQ 08-08).</summary>
public interface IGeneradorHistorialManualPuestoPdf
{
    byte[] Generar(HistorialManualPdfDatos datos);
}
