namespace Gente360.Dominio.Seguridad;

/// <summary>
/// Poblacion visible para un actor (RF-SEG-02). <see cref="UnidadIds"/> nulo = alcance TOTAL (sin restriccion);
/// un conjunto (posiblemente vacio) = solo las personas cuya unidad esta en el conjunto. Falla cerrada: el conjunto
/// vacio no deja ver a nadie.
/// </summary>
public sealed record AlcanceVisible(IReadOnlySet<long>? UnidadIds)
{
    public static readonly AlcanceVisible Total = new((IReadOnlySet<long>?)null);
    public static readonly AlcanceVisible Vacio = new(new HashSet<long>());

    public bool EsTotal => UnidadIds is null;

    /// <summary>Una persona de la unidad indicada (nula = sin unidad) es visible?</summary>
    public bool Permite(long? unidadId) => UnidadIds is null || (unidadId is { } u && UnidadIds.Contains(u));
}

public interface IAlcancePoblacion
{
    /// <summary>
    /// Alcance del actor dentro de su institucion: total si es admin (institucion/plataforma) o tiene
    /// personas.ver.todas; si no, la unidad de su nombramiento vigente hoy y todas sus descendientes; y vacio
    /// si no tiene persona ligada, nombramiento vigente o unidad.
    /// </summary>
    Task<AlcanceVisible> ResolverAsync(Usuario actor, long institucionId, CancellationToken ct = default);
}
