using Gente360.Dominio.Planillas.Insumos;

namespace Gente360.Dominio.Planillas.Pluses;

public enum EstadoBase { Disponible, SinCategoria, SinEscala }

/// <summary>Esquema: el de la escala; sin escala, el del Tipo de la categoría; null solo sin categoría. Monto solo si Estado == Disponible.</summary>
public sealed record BasePuesto(EstadoBase Estado, long? CategoriaSalarialId, EsquemaSalarial? Esquema, decimal? Monto);

public sealed record ValorVigente(long Id, ModoValor? Modo, decimal? Numero, string? Texto, DateOnly VigenteDesde, DateOnly? VigenteHasta);

public sealed record ColumnaDelPlus(long ColumnaId, string Nombre, TipoDatoColumna TipoDato, int Orden, ValorVigente? Valor);

public sealed record PlusDelPuesto(long PlusPuestoId, long PlusId, string Codigo, string Nombre, TipoPlus Tipo,
    DateOnly AsignadoDesde, IReadOnlyList<ColumnaDelPlus> Columnas, ResultadoPlusPuesto Resultado);

/// <summary>TotalFijo: base + MontoFijo de todo plus Calculado; con esquema Global es el monto global; null si no hay base.</summary>
public sealed record EstructuraPuesto(long PlazaId, BasePuesto Base, IReadOnlyList<PlusDelPuesto> Pluses, decimal? TotalFijo);

/// <summary>Estructura salarial legal de un puesto a una fecha (solo lectura). El Inc 35 la consume para calcular la planilla.</summary>
public interface IEstructuraSalarial
{
    /// <summary>Null = el plus no está asignado al puesto en esa fecha.</summary>
    Task<ResultadoPlusPuesto?> PlusDelPuestoAsync(long inst, long plazaId, long plusId, DateOnly fecha, CancellationToken ct);

    Task<EstructuraPuesto> PuestoAsync(long inst, long plazaId, DateOnly fecha, CancellationToken ct);

    /// <summary>Varias plazas en bloque (sin N+1); PuestoAsync delega aquí. Una plaza que no existe sale SinCategoria y sin pluses.</summary>
    Task<IReadOnlyDictionary<long, EstructuraPuesto>> PuestosAsync(long inst, IReadOnlyCollection<long> plazaIds, DateOnly fecha, CancellationToken ct);
}
