namespace Gente360.Dominio.Planillas.Parametros;

/// <summary>Parametro nacional APROBADO vigente en una fecha.</summary>
public sealed record ParametroVigente(
    long Id, string Codigo, TipoParametro Tipo, ValorParametro Valor, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Norma);

/// <summary>Consulta de parametros legales nacionales para el calculo (solo lectura; cualquier sesion).</summary>
public interface IParametrosLegales
{
    /// <summary>
    /// El parametro <paramref name="codigo"/> APROBADO cuya vigencia [desde, hasta) contiene <paramref name="fecha"/>;
    /// null si no hay ninguno. Las propuestas pendientes o rechazadas nunca cuentan.
    /// </summary>
    Task<ParametroVigente?> VigenteAsync(string codigo, DateOnly fecha, CancellationToken ct);
}
