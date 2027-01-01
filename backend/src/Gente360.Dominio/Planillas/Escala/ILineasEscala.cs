using Gente360.Dominio.Catalogos;

namespace Gente360.Dominio.Planillas.Escala;

/// <summary>Montos de una categoria en una escala aprobada: el monto base y, si lo tiene, el monto global (Inc 38).</summary>
public sealed record LineaEscalaMontos(long EscalaId, int EscalaNumero, DateOnly FechaAplicacion, bool AplicaSalarioGlobal,
    TipoCategoriaSalarial Tipo, decimal? MontoBase, decimal? MontoGlobal);

/// <summary>Lectura de las lineas de la escala salarial aprobada con sus dos montos (base y global).</summary>
public interface ILineasEscala
{
    /// <summary>Linea (no retirada) de la escala Aprobada vigente a la fecha (misma regla que MontoAprobadoAsync); null si no hay.</summary>
    Task<LineaEscalaMontos?> VigenteAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct);

    /// <summary>Linea de una escala Aprobada concreta; null si la escala no esta Aprobada o no tiene la categoria.</summary>
    Task<LineaEscalaMontos?> DeEscalaAsync(long inst, long escalaId, long categoriaSalarialId, CancellationToken ct);

    /// <summary>Menor fecha de aplicacion entre las escalas Aprobadas (A1 de la regla 7.1); null si no hay.</summary>
    Task<DateOnly?> PrimeraAplicacionAsync(long inst, CancellationToken ct);
}
