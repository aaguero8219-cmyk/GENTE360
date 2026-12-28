namespace Gente360.Dominio.Asistencia;

public interface IAsignacionSitioRepositorio
{
    Task<AsignacionSitio?> VigentePorPersonaAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default);
    Task<AsignacionSitio?> VigentePorUnidadAsync(long inst, long unidadId, DateOnly fecha, CancellationToken ct = default);
    /// <summary>Crea la asignacion. Exige exactamente uno de UnidadId/PersonaId (ArgumentException si no).</summary>
    Task<AsignacionSitio> AsignarAsync(long inst, AsignacionSitio datos, CancellationToken ct = default);
}
