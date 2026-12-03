namespace Gente360.Dominio.Notificaciones;

public interface ICursorNotificacionRepositorio
{
    Task<CursorNotificacion> ObtenerOCrearAsync(long inst, CancellationToken ct = default);
    Task GuardarCursorAsync(long inst, CursorNotificacion c, CancellationToken ct = default);
}
