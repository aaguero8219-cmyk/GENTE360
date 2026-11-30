namespace Gente360.Dominio.Vacaciones;

public interface IAprobadorVacacionesRepositorio
{
    Task<IReadOnlyList<AprobadorVacaciones>> ListarPorUnidadAsync(long inst, long unidadId, CancellationToken ct = default);
    Task<long> AgregarAsync(AprobadorVacaciones a, long usuarioId, CancellationToken ct = default);
    Task EliminarAsync(long inst, long id, long usuarioId, CancellationToken ct = default);
    /// <summary>Unidades donde la persona es aprobadora.</summary>
    Task<IReadOnlySet<long>> UnidadesDePersonaAsync(long inst, long personaId, CancellationToken ct = default);
}
