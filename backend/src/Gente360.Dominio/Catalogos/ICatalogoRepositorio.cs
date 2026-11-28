namespace Gente360.Dominio.Catalogos;

public interface ICatalogoRepositorio
{
    /// <summary>Unidades bajo <paramref name="unidadId"/> (de la institucion actual por RLS). Null si no existe.</summary>
    Task<IReadOnlyList<Unidad>?> DescendientesAsync(long unidadId, CancellationToken ct = default);

    /// <summary>
    /// Valida el padre propuesto: debe existir en la institucion actual y no crear un ciclo
    /// (ni ser la propia unidad ni uno de sus descendientes). Devuelve el mensaje de error o null si es valido.
    /// </summary>
    Task<string?> ValidarPadreAsync(long? unidadId, long? padreId, CancellationToken ct = default);
}
