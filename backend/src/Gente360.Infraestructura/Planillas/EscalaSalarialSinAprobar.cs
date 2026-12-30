using Gente360.Dominio.Planillas.Insumos;

namespace Gente360.Infraestructura.Planillas;

/// <summary>
/// Escala salarial mientras no exista una escala aprobada y versionada (R1): siempre null. No usa
/// <c>CategoriaSalarial.SalarioBase</c>, que no tiene aprobacion ni version; con null el reporte informa escala_sin_monto y no
/// compara. El Inc 32 reemplaza este registro en Program.cs.
/// </summary>
public sealed class EscalaSalarialSinAprobar : IEscalaSalarial
{
    public Task<MontoEscala?> MontoAprobadoAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct) =>
        Task.FromResult<MontoEscala?>(null);
}
