using Gente360.Dominio.Catalogos;

namespace Gente360.Dominio.Planillas.Insumos;

/// <summary>Monto aprobado de la escala salarial para una categoria, vigente desde una fecha.</summary>
public sealed record MontoEscala(decimal Monto, TipoCategoriaSalarial Tipo, DateOnly VigenteDesde);

/// <summary>
/// Costura de la escala salarial (R1). Mientras no exista una escala aprobada y versionada (Inc 32), el registro es
/// <c>EscalaSalarialSinAprobar</c>, que siempre devuelve null: la escala manda (D1) y no se inventa con
/// <c>CategoriaSalarial.SalarioBase</c>, que no tiene aprobacion ni version.
/// </summary>
public interface IEscalaSalarial
{
    Task<MontoEscala?> MontoAprobadoAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct);
}
