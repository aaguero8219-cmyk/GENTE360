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

/// <summary>Un item (competencia, experiencia, etc.) del manual a firmar.</summary>
public sealed record ItemManualPdf(string Tipo, string Texto);

/// <summary>Contenido de la version del Manual de Puestos que se envia a firma digital (RUBRICA).</summary>
public sealed record ManualPuestoPdfDatos(
    string CodigoClase, string NombreClase, int Version, string Proposito, string ResultadosEsperados, string ImpactoGestion,
    string RelacionesTrabajo, string ActivosEquipoMateriales, string IndependenciaFuncional, string? SupervisionEjercida,
    string MedioAmbiente, string? ExigenciasFisicas, string PersonalACargo, string? Categoria, string? Observacion,
    IReadOnlyList<ItemManualPdf> Items, string Firmante);

/// <summary>Genera el PDF de la version del Manual de Puestos a firmar digitalmente.</summary>
public interface IGeneradorManualPuestoPdf
{
    byte[] Generar(ManualPuestoPdfDatos datos);
}
