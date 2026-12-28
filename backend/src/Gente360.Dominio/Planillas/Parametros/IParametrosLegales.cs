namespace Gente360.Dominio.Planillas.Parametros;

/// <summary>Parametro APROBADO vigente en una fecha (nacional o, en <see cref="ParametroAplicable"/>, institucional).</summary>
public sealed record ParametroVigente(
    long Id, string Codigo, TipoParametro Tipo, ValorParametro Valor, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Norma);

/// <summary>De donde sale el valor aplicable.</summary>
public enum OrigenParametro
{
    Nacional,
    Institucion,
}

/// <summary>
/// Valor que aplica a una institucion: su excepcion aprobada o, si no hay, el nacional. <see cref="RequiereRevision"/>
/// solo puede ser true con origen Institucion (ver <see cref="ParametroInstitucion.RequiereRevision"/>).
/// </summary>
public sealed record ParametroAplicable(OrigenParametro Origen, ParametroVigente Parametro, bool RequiereRevision);

/// <summary>Consulta de parametros legales para el calculo (solo lectura).</summary>
public interface IParametrosLegales
{
    /// <summary>
    /// El parametro <paramref name="codigo"/> APROBADO cuya vigencia [desde, hasta) contiene <paramref name="fecha"/>;
    /// null si no hay ninguno. Las propuestas pendientes o rechazadas nunca cuentan.
    /// </summary>
    Task<ParametroVigente?> VigenteAsync(string codigo, DateOnly fecha, CancellationToken ct);

    /// <summary>
    /// Para la institucion <paramref name="institucionId"/>: su excepcion APROBADA que cubre <paramref name="fecha"/>
    /// o, si no existe, el valor nacional aprobado; null si no hay ninguno. Indica el origen.
    /// </summary>
    Task<ParametroAplicable?> VigenteParaAsync(long institucionId, string codigo, DateOnly fecha, CancellationToken ct);
}
