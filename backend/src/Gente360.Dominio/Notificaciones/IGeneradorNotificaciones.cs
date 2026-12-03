namespace Gente360.Dominio.Notificaciones;

/// <summary>
/// Materializa notificaciones a partir de la bitacora. Es una unidad de trabajo sin dependencia del loop del
/// worker: se le pasa la institucion y el "ahora" (TimeProvider aguas arriba), para poder probarlo con reloj falso.
/// </summary>
public interface IGeneradorNotificaciones
{
    /// <summary>
    /// Escanea las filas de bitacora nuevas (desde el cursor) de la institucion, mapea el conjunto curado de
    /// acciones a tipos del catalogo, resuelve destinatarios y crea notificaciones idempotentes. Devuelve cuantas creo.
    /// </summary>
    Task<int> GenerarEventosAsync(long inst, DateTimeOffset ahora, CancellationToken ct = default);
}
