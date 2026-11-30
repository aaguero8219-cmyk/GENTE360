namespace Gente360.Dominio.Vacaciones;

public interface IProgramaVacacionesRepositorio
{
    Task<long> CrearAsync(ProgramaVacaciones p, long usuarioId, CancellationToken ct = default);
    Task<ProgramaVacaciones?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<IReadOnlyList<ProgramaVacaciones>> ListarAsync(long inst, CancellationToken ct = default);
    /// <summary>Reemplaza el conjunto de tramos del programa por los del objeto.</summary>
    Task ActualizarAsync(ProgramaVacaciones p, long usuarioId, CancellationToken ct = default);
    Task DesactivarAsync(long inst, long id, long usuarioId, CancellationToken ct = default);
}
