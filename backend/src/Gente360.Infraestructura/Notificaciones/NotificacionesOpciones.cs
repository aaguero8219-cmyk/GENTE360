namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Seccion "Notificaciones": cadencias del worker y tope de reintentos de la cola de entrega. Todos los
/// valores tienen default razonable; la seccion es opcional.
/// </summary>
public sealed class NotificacionesOpciones
{
    public const string Seccion = "Notificaciones";

    /// <summary>Cada cuantos minutos el worker escanea eventos de la bitacora.</summary>
    public int MinutosEventos { get; set; } = 5;

    /// <summary>Hora del dia (0..23, CR) a la que corre el pase de vencimientos + digest.</summary>
    public int HoraDigest { get; set; } = 6;

    /// <summary>Intentos maximos de entrega por (notificacion, canal) antes de dejarla fallida en firme.</summary>
    public int TopeReintentos { get; set; } = 5;
}
