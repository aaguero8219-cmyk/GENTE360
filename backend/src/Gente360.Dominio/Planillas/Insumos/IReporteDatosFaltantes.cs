namespace Gente360.Dominio.Planillas.Insumos;

/// <summary>
/// Reporte de datos faltantes de la planilla a una fecha (Inc 33, R14). Solo informa; el Inc 35 lo reutiliza antes de
/// calcular para saber a quien no puede calcular (severidad Bloquea).
/// </summary>
public interface IReporteDatosFaltantes
{
    Task<IReadOnlyList<DatoFaltante>> GenerarAsync(long inst, DateOnly fecha, CancellationToken ct);
}
