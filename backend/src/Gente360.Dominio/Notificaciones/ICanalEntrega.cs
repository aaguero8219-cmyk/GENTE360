namespace Gente360.Dominio.Notificaciones;

/// <summary>
/// Un canal de entrega (correo, push, ...). El procesador de la cola despacha cada entrega al canal cuyo
/// <see cref="Canal"/> coincide. Sumar un canal nuevo (FCM, SMS, ...) es implementar otra de estas.
/// </summary>
public interface ICanalEntrega
{
    /// <summary>Canal que atiende esta implementacion.</summary>
    CanalEntrega Canal { get; }

    /// <summary>
    /// Entrega la notificacion por este canal. No lanza por fallas esperables de envio: las reporta con
    /// <see cref="ResultadoEnvio"/>. Filtra todo por <paramref name="inst"/> ademas de la RLS.
    /// </summary>
    Task<ResultadoEnvio> EnviarAsync(long inst, Notificacion n, CancellationToken ct);
}

/// <summary>
/// Resultado de intentar entregar por un canal.
/// <list type="bullet">
/// <item><see cref="Enviada"/>: se entrego al menos a un destino.</item>
/// <item><see cref="Omitida"/>: el canal no esta configurado o no hay a quien entregar; NO es una falla.</item>
/// <item><see cref="Fallida"/>: error transitorio o de red; la entrega se reintenta hasta el tope.</item>
/// <item><see cref="SuscripcionExpirada"/>: push, todas las suscripciones expiraron (404/410) y ya se desactivaron.</item>
/// </list>
/// </summary>
public enum ResultadoEnvio { Enviada, Omitida, Fallida, SuscripcionExpirada }
