using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using MailKit; // IMailTransportExtensions.SendAsync(MimeMessage, ...)
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Gente360.Infraestructura.Notificaciones.Canales;

/// <summary>
/// Canal de correo (SMTP) via MailKit. Si la seccion "Correo" no tiene Host, el canal se OMITE (no es una falla):
/// el sistema in-app sigue igual. El destinatario es el correo del usuario de la notificacion. Un fallo de red o
/// de SMTP se reporta como <see cref="ResultadoEnvio.Fallida"/> para que la cola reintente. Filtra por institucion.
/// </summary>
public sealed class CanalCorreo(
    Gente360DbContext db,
    IOptions<CorreoOpciones> opciones,
    ILogger<CanalCorreo> log) : ICanalEntrega
{
    public CanalEntrega Canal => CanalEntrega.Correo;

    public async Task<ResultadoEnvio> EnviarAsync(long inst, Notificacion n, CancellationToken ct)
    {
        var o = opciones.Value;
        if (string.IsNullOrWhiteSpace(o.Host)) return ResultadoEnvio.Omitida; // canal sin configurar

        var destino = await db.Usuarios.AsNoTracking()
            .Where(u => u.InstitucionId == inst && u.Id == n.UsuarioId)
            .Select(u => u.Correo)
            .FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(destino)) return ResultadoEnvio.Omitida; // sin destinatario: nada que entregar

        try
        {
            var mensaje = Construir(o, destino, n);
            using var cliente = new SmtpClient();
            var seguridad = o.UsarTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto;
            await cliente.ConnectAsync(o.Host, o.Puerto, seguridad, ct);
            if (!string.IsNullOrWhiteSpace(o.Usuario))
                await cliente.AuthenticateAsync(o.Usuario, o.Password, ct);
            await cliente.SendAsync(mensaje, ct);
            await cliente.DisconnectAsync(true, ct);
            return ResultadoEnvio.Enviada;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Fallo al enviar correo de la notificacion {Id} a la institucion {Inst}", n.Id, inst);
            return ResultadoEnvio.Fallida; // la cola reintentara hasta el tope
        }
    }

    /// <summary>
    /// Arma el MimeMessage: asunto = titulo; cuerpo HTML simple con el enlace profundo hecho absoluto contra
    /// <see cref="CorreoOpciones.UrlBase"/> (si hay). Es estatico para poder probar el armado sin SMTP.
    /// </summary>
    public static MimeMessage Construir(CorreoOpciones o, string destino, Notificacion n)
    {
        var enlace = EnlaceAbsoluto(o.UrlBase, n.Ruta);
        var cuerpo = System.Net.WebUtility.HtmlEncode(n.Cuerpo);
        var html =
            $"<p>{cuerpo}</p>" +
            (string.IsNullOrWhiteSpace(enlace) ? "" : $"<p><a href=\"{enlace}\">Ver en Gente 360</a></p>");

        var mensaje = new MimeMessage();
        mensaje.From.Add(MailboxAddress.Parse(string.IsNullOrWhiteSpace(o.Remitente) ? o.Usuario : o.Remitente));
        mensaje.To.Add(MailboxAddress.Parse(destino));
        mensaje.Subject = n.Titulo;
        mensaje.Body = new BodyBuilder { HtmlBody = html }.ToMessageBody();
        return mensaje;
    }

    /// <summary>Hace absoluta la ruta contra la base; si no hay base devuelve la ruta tal cual.</summary>
    public static string EnlaceAbsoluto(string? urlBase, string? ruta)
    {
        ruta ??= "";
        if (string.IsNullOrWhiteSpace(urlBase)) return ruta;
        return urlBase.TrimEnd('/') + "/" + ruta.TrimStart('/');
    }
}
