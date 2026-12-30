using Gente360.Dominio.Catalogos;

namespace Gente360.Dominio.Planillas.Insumos;

/// <summary>Monto aprobado de la escala salarial para una categoria, vigente desde una fecha.</summary>
public sealed record MontoEscala(decimal Monto, TipoCategoriaSalarial Tipo, DateOnly VigenteDesde);

/// <summary>
/// Costura de la escala salarial (R1). La implementacion real es <c>EscalaSalarialAprobada</c> (Inc 32): devuelve el monto de la
/// escala aprobada vigente a la fecha, o null si no hay ninguna (la escala manda, D1: no se inventa con
/// <c>CategoriaSalarial.SalarioBase</c>, que no tiene aprobacion ni version).
/// </summary>
public interface IEscalaSalarial
{
    Task<MontoEscala?> MontoAprobadoAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct);
}
