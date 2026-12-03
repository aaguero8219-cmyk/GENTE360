namespace Gente360.Dominio.Notificaciones;

/// <summary>Cola de entregas por canal (correo / push) de cada notificacion.</summary>
public interface IEntregaRepositorio
{
    Task EncolarAsync(long inst, long notificacionId, IReadOnlyList<CanalEntrega> canales, CancellationToken ct = default);
    Task<IReadOnlyList<EntregaNotificacion>> PendientesAsync(long inst, int tope, CancellationToken ct = default);
    Task ActualizarEntregaAsync(long inst, EntregaNotificacion e, CancellationToken ct = default);
}
