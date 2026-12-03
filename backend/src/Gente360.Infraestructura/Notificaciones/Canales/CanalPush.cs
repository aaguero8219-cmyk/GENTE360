using System.Net;
using System.Text.Json;
using Gente360.Dominio.Notificaciones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebPush;

namespace Gente360.Infraestructura.Notificaciones.Canales;

/// <summary>
/// Canal de push del navegador (Web Push / VAPID) via el paquete WebPush. Si la seccion "Vapid" no esta completa,
/// el canal se OMITE (no es una falla). Envia a CADA suscripcion activa del usuario; una suscripcion que responde
/// 404/410 expiro y se desactiva (<c>activa=false</c>). Resultado: si al menos un envio tuvo exito -> Enviada; si
/// hubo otros errores -> Fallida (la cola reintenta); si solo hubo expiradas (o ninguna suscripcion) -> no hay a
/// quien entregar. Filtra por institucion.
/// </summary>
public sealed class CanalPush : ICanalEntrega
{
    private readonly ISuscripcionPushRepositorio _suscripciones;
    private readonly IOptions<VapidOpciones> _opciones;
    private readonly ILogger<CanalPush> _log;
    private readonly WebPushClient _cliente;

    public CanalPush(
        ISuscripcionPushRepositorio suscripciones,
        IOptions<VapidOpciones> opciones,
        ILogger<CanalPush> log,
        HttpClient? http = null)
    {
        _suscripciones = suscripciones;
        _opciones = opciones;
        _log = log;
        // El ctor con HttpClient permite inyectar un transporte de prueba (sin servidor real).
        _cliente = http is null ? new WebPushClient() : new WebPushClient(http);
    }

    public CanalEntrega Canal => CanalEntrega.Push;

    public async Task<ResultadoEnvio> EnviarAsync(long inst, Notificacion n, CancellationToken ct)
    {
        var o = _opciones.Value;
        if (!o.Configurado) return ResultadoEnvio.Omitida; // sin VAPID

        var activas = await _suscripciones.ActivasDeUsuarioAsync(inst, n.UsuarioId, ct);
        if (activas.Count == 0) return ResultadoEnvio.Omitida; // nadie suscrito

        var vapid = new VapidDetails(o.Sujeto, o.ClavePublica, o.ClavePrivada);
        var payload = JsonSerializer.Serialize(new { titulo = n.Titulo, cuerpo = n.Cuerpo, ruta = n.Ruta });

        var enviadaAlguna = false;
        var expiradas = 0;
        Exception? ultimaFalla = null;

        foreach (var s in activas)
        {
            try
            {
                var sub = new PushSubscription(s.Endpoint, s.ClaveP256dh, s.ClaveAuth);
                await _cliente.SendNotificationAsync(sub, payload, vapid, ct);
                enviadaAlguna = true;
            }
            catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                // 404/410: la suscripcion ya no existe en el push service -> desactivar.
                await _suscripciones.DesactivarAsync(inst, n.UsuarioId, s.Endpoint, ct);
                expiradas++;
            }
            catch (Exception ex)
            {
                ultimaFalla = ex;
                _log.LogWarning(ex, "Fallo al enviar push a la suscripcion {Id} (institucion {Inst})", s.Id, inst);
            }
        }

        if (enviadaAlguna) return ResultadoEnvio.Enviada;
        if (ultimaFalla is not null) return ResultadoEnvio.Fallida; // error real: que la cola reintente
        return expiradas > 0 ? ResultadoEnvio.SuscripcionExpirada : ResultadoEnvio.Omitida;
    }
}
