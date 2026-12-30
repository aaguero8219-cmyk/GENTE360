namespace Gente360.Dominio.Planillas.Motor;

public enum ClaseLinea { Pago, CargaPersona, Renta, Rebajo, CargaPatronal }

public sealed record LineaResultado(
    ClaseLinea Clase, string Origen, string Descripcion, decimal? Base, decimal? Cantidad, decimal? Tasa,
    decimal Monto, decimal? MontoSolicitado, string Explicacion,
    bool Cotiza, bool GravaRenta, bool SumaAguinaldo, bool SumaSalarioEscolar);

public sealed record ResultadoCalculo(
    bool ConError, string? CodigoError, IReadOnlyList<LineaResultado> Lineas, IReadOnlyList<string> Alertas,
    decimal Bruto, decimal CargasPersona, decimal Renta, decimal OtrasRebajas, decimal Neto,
    decimal CargasPatronales, bool RequiereRevision);
