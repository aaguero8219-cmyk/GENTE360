namespace Gente360.Dominio.Planillas.Escala;

/// <summary>Indica si la institucion tiene alguna escala salarial aprobada (los montos del catalogo pasan a fijarlos las escalas).</summary>
public interface IEscalasAprobadas
{
    Task<bool> HayAlgunaAsync(long inst, CancellationToken ct);
}
