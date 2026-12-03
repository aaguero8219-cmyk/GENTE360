namespace Gente360.Dominio.Notificaciones;

/// <summary>Notificaciones in-app. Toda consulta filtra por institucion ademas de la RLS.</summary>
public interface INotificacionRepositorio
{
    /// <summary>True si inserto; false si ya existia una con la misma <c>ClaveDedup</c> en la institucion.</summary>
    Task<bool> CrearSiAusenteAsync(long inst, Notificacion n, CancellationToken ct = default);
    Task<(IReadOnlyList<Notificacion> Items, int Total)> MiasAsync(long inst, long usuarioId, bool soloNoLeidas, int pagina, int tamano, CancellationToken ct = default);
    Task<int> ConteoNoLeidasAsync(long inst, long usuarioId, CancellationToken ct = default);
    /// <summary>False si no existe para (institucion, usuario, id): equivale a 404.</summary>
    Task<bool> MarcarLeidaAsync(long inst, long usuarioId, long id, DateTimeOffset ahora, CancellationToken ct = default);
    Task<int> LeerTodasAsync(long inst, long usuarioId, DateTimeOffset ahora, CancellationToken ct = default);
}
