using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gente360.Infraestructura.Notificaciones.Canales;

/// <summary>
/// Procesa la cola de entrega (correo/push) de una institucion: lee las entregas PENDIENTES, despacha cada una al
/// <see cref="ICanalEntrega"/> cuyo canal coincide, y mapea el <see cref="ResultadoEnvio"/> al estado de la fila.
/// <para>
/// Mapeo: <b>Enviada</b> -&gt; estado Enviada + fecha_envio; <b>Omitida</b> (canal sin config / sin destino) -&gt; estado
/// Omitida, NO es fallo y NO bloquea a las demas; <b>Fallida</b> (o el canal lanza) -&gt; intentos++ y la entrega sigue
/// PENDIENTE para reintentar hasta <see cref="NotificacionesOpciones.TopeReintentos"/>; al alcanzar el tope queda
/// Fallida en firme (ya no vuelve a ser pendiente); <b>SuscripcionExpirada</b> -&gt; Omitida (el canal ya desactivo la
/// suscripcion, no hay a quien entregar).
/// </para>
/// Una entrega que lance no detiene a las demas (try/catch por entrega). Doble barrera: todo filtra por institucion.
/// </summary>
public sealed class ProcesadorEntregas(
    Gente360DbContext db,
    IEntregaRepositorio entregas,
    IEnumerable<ICanalEntrega> canales,
    IOptions<NotificacionesOpciones> opciones,
    TimeProvider reloj,
    ILogger<ProcesadorEntregas> log)
{
    /// <summary>Procesa hasta <paramref name="tope"/> entregas pendientes. Devuelve cuantas quedaron ENVIADAS.</summary>
    public async Task<int> ProcesarEntregasAsync(long inst, int tope, CancellationToken ct = default)
    {
        var topeReintentos = opciones.Value.TopeReintentos;
        var pendientes = await entregas.PendientesAsync(inst, tope, ct);
        var enviadas = 0;

        foreach (var e in pendientes)
        {
            try
            {
                if (await ProcesarUnaAsync(inst, e, topeReintentos, ct)) enviadas++;
            }
            catch (Exception ex)
            {
                // Falla inesperada (incluye que el canal lance): se trata como fallo reintentable y NO detiene al resto.
                log.LogError(ex, "Error al procesar la entrega {Id} (institucion {Inst})", e.Id, inst);
                MarcarFallida(e, Recortar(ex.Message), topeReintentos);
                await GuardarSilencioso(inst, e, ct);
            }
        }

        return enviadas;
    }

    /// <summary>Procesa una entrega y la persiste. Devuelve true solo si quedo ENVIADA.</summary>
    private async Task<bool> ProcesarUnaAsync(long inst, EntregaNotificacion e, int topeReintentos, CancellationToken ct)
    {
        var notificacion = await db.Notificaciones.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == e.NotificacionId, ct);
        if (notificacion is null)
        {
            // La notificacion no existe (no deberia pasar): se omite para no reintentar en vano.
            e.Estado = EstadoEntrega.Omitida;
            e.UltimoError = "La notificacion asociada no existe.";
            await entregas.ActualizarEntregaAsync(inst, e, ct);
            return false;
        }

        var canal = canales.FirstOrDefault(c => c.Canal == e.Canal);
        if (canal is null)
        {
            // No hay canal registrado para este canal: se omite (no es un fallo que convenga reintentar).
            e.Estado = EstadoEntrega.Omitida;
            e.UltimoError = $"No hay canal registrado para {e.Canal}.";
            await entregas.ActualizarEntregaAsync(inst, e, ct);
            return false;
        }

        var resultado = await canal.EnviarAsync(inst, notificacion, ct);
        var enviada = false;
        switch (resultado)
        {
            case ResultadoEnvio.Enviada:
                e.Estado = EstadoEntrega.Enviada;
                e.FechaEnvio = reloj.GetUtcNow();
                e.UltimoError = null;
                enviada = true;
                break;
            case ResultadoEnvio.Omitida:
            case ResultadoEnvio.SuscripcionExpirada: // el canal ya desactivo la(s) suscripcion(es); nada que entregar
                e.Estado = EstadoEntrega.Omitida;
                break;
            case ResultadoEnvio.Fallida:
            default:
                MarcarFallida(e, "El canal reporto una falla de entrega.", topeReintentos);
                break;
        }

        await entregas.ActualizarEntregaAsync(inst, e, ct);
        return enviada;
    }

    /// <summary>
    /// Suma un intento y deja la entrega reintentable (PENDIENTE) hasta el tope; al alcanzarlo la marca FALLIDA en
    /// firme (PendientesAsync ya no la devuelve, asi que deja de reintentarse).
    /// </summary>
    private static void MarcarFallida(EntregaNotificacion e, string error, int topeReintentos)
    {
        e.Intentos++;
        e.UltimoError = error;
        e.Estado = e.Intentos >= topeReintentos ? EstadoEntrega.Fallida : EstadoEntrega.Pendiente;
    }

    private async Task GuardarSilencioso(long inst, EntregaNotificacion e, CancellationToken ct)
    {
        try { await entregas.ActualizarEntregaAsync(inst, e, ct); }
        catch (Exception ex) { log.LogError(ex, "No se pudo persistir el estado de la entrega {Id}", e.Id); }
    }

    private static string Recortar(string s) => s.Length <= 500 ? s : s[..500];
}
