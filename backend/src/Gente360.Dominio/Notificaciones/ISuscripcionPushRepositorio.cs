namespace Gente360.Dominio.Notificaciones;

public interface ISuscripcionPushRepositorio
{
    /// <summary>Idempotente por endpoint: si existe actualiza claves/agente y la reactiva.</summary>
    Task GuardarAsync(long inst, SuscripcionPush s, CancellationToken ct = default);
    Task DesactivarAsync(long inst, long usuarioId, string endpoint, CancellationToken ct = default);
    Task<IReadOnlyList<SuscripcionPush>> ActivasDeUsuarioAsync(long inst, long usuarioId, CancellationToken ct = default);
}
