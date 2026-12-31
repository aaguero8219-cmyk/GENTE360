namespace Gente360.Dominio.Expediente.Anualidades;

public enum ResultadoAnualidad { Ok, PersonaInexistente, DocumentoInvalido, Traslape, EstadoInvalido, MismaPersona }

public interface IReconocimientoAnualidadRepositorio
{
    Task<IReadOnlyList<ReconocimientoAnualidad>> ListarAsync(long institucionId, long personaId, CancellationToken ct = default);
    Task<ReconocimientoAnualidad?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default);

    /// <summary>Alta en Registrado + bitacora. Bajo bloqueo de la persona: no admite anios ni tramos que ya cubra otro registro activo.</summary>
    Task<ResultadoAnualidad> AgregarAsync(ReconocimientoAnualidad r, CancellationToken ct = default);

    /// <summary>Aprueba, rechaza (desde Registrado; nunca quien registro) o anula (desde Registrado o Aprobado) + bitacora.</summary>
    Task<ResultadoAnualidad> ResolverAsync(long institucionId, long id, EstadoAnualidad nuevo, long usuarioId, string? motivo, CancellationToken ct = default);
}
