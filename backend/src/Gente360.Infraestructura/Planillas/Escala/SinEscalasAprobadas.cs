using Gente360.Dominio.Planillas.Escala;

namespace Gente360.Infraestructura.Planillas.Escala;

/// <summary>Implementacion provisional (Inc 32 Task 1): nunca hay escalas aprobadas. La Task 4 la reemplaza.</summary>
public sealed class SinEscalasAprobadas : IEscalasAprobadas
{
    public Task<bool> HayAlgunaAsync(long inst, CancellationToken ct) => Task.FromResult(false);
}
