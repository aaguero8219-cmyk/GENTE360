namespace Gente360.Dominio.Expediente;

public interface IDependienteFamiliarRepositorio
{
    Task<IReadOnlyList<DependienteFamiliar>> ListarActivosAsync(long institucionId, long personaId, CancellationToken ct = default);

    /// <summary>Baja logica de los activos actuales e insercion de los nuevos (activos), en una transaccion; con bitacora.</summary>
    Task ReemplazarConjuntoAsync(long institucionId, long personaId, IReadOnlyList<DependienteFamiliar> nuevos, long actorId,
        CancellationToken ct = default);
}
