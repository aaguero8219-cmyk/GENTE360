using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Gente360.Infraestructura.Notificaciones;

/// <summary>
/// Entrega de una clave temporal DIRECTO al correo de la cuenta, sin pasar por quien la crea. Existe para que nadie
/// controle dos cuentas a la vez: si la clave temporal de la segunda cuenta de plataforma volviera a quien la crea, esa
/// persona podria ingresar con ella, cambiarla y proponer y aprobar sola un parametro nacional (doble aprobacion).
/// No usa la cola de notificaciones a proposito: la cola guarda el cuerpo en la base y la clave no debe persistirse.
/// Envio sincrono: si falla, lanza y quien llama no crea la cuenta.
/// </summary>
public interface IEnvioClaveTemporal
{
    /// <summary>Hay canal SMTP completo (Host y remitente). Sin canal no se puede entregar la clave.</summary>
    bool Configurado { get; }

    Task EnviarAsync(string correo, string nombre, string clave, CancellationToken ct);

    /// <summary>
    /// Aviso (SIN clave) a las demas cuentas de plataforma de que se creo una nueva: control de deteccion contra quien
    /// cree una cuenta con un correo propio para quedarse con las dos.
    /// </summary>
    Task AvisarAltaAsync(IReadOnlyList<string> destinatarios, string correoNuevo, string nombreNuevo, CancellationToken ct);
}

public sealed class EnvioClaveTemporalSmtp(IOptions<CorreoOpciones> opciones) : IEnvioClaveTemporal
{
    public bool Configurado => !string.IsNullOrWhiteSpace(opciones.Value.Host)
        && (!string.IsNullOrWhiteSpace(opciones.Value.Remitente) || !string.IsNullOrWhiteSpace(opciones.Value.Usuario));

    public async Task EnviarAsync(string correo, string nombre, string clave, CancellationToken ct)
    {
        if (!Configurado) throw new InvalidOperationException("No hay canal de correo configurado.");
        using var mensaje = Construir(opciones.Value, correo, nombre, clave);
        await EnviarMensajeAsync(mensaje, ct);
    }

    public async Task AvisarAltaAsync(IReadOnlyList<string> destinatarios, string correoNuevo, string nombreNuevo, CancellationToken ct)
    {
        if (!Configurado || destinatarios.Count == 0) return;
        using var mensaje = ConstruirAviso(opciones.Value, destinatarios, correoNuevo, nombreNuevo);
        await EnviarMensajeAsync(mensaje, ct);
    }

    /// <summary>
    /// Envia con un tope de 30 s (la transaccion de quien llama queda abierta mientras tanto). Una vez aceptado el
    /// mensaje, un fallo al cerrar la conexion no cuenta como fallo del envio.
    /// </summary>
    private async Task EnviarMensajeAsync(MimeMessage mensaje, CancellationToken ct)
    {
        var o = opciones.Value;
        using var cliente = new SmtpClient { Timeout = 30_000 };
        var seguridad = o.UsarTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto;
        await cliente.ConnectAsync(o.Host, o.Puerto, seguridad, ct);
        if (!string.IsNullOrWhiteSpace(o.Usuario))
            await cliente.AuthenticateAsync(o.Usuario, o.Password, ct);
        await cliente.SendAsync(mensaje, ct);
        try { await cliente.DisconnectAsync(true, CancellationToken.None); }
        catch (Exception) { /* el mensaje ya fue aceptado por el servidor */ }
    }

    /// <summary>Aviso a las demas cuentas de plataforma: correo y nombre de la cuenta nueva, nunca la clave.</summary>
    public static MimeMessage ConstruirAviso(CorreoOpciones o, IReadOnlyList<string> destinatarios, string correoNuevo, string nombreNuevo)
    {
        static string H(string s) => System.Net.WebUtility.HtmlEncode(s);
        var html =
            $"<p>Se cre\u00f3 una cuenta de plataforma nueva en Gente 360: {H(nombreNuevo)} ({H(correoNuevo)}).</p>" +
            "<p>Las cuentas de plataforma aprueban par\u00e1metros nacionales con doble aprobaci\u00f3n. Si no reconoce esta " +
            "cuenta o el correo no pertenece a otra persona, rep\u00f3rtelo de inmediato.</p>";
        var mensaje = new MimeMessage();
        mensaje.From.Add(MailboxAddress.Parse(string.IsNullOrWhiteSpace(o.Remitente) ? o.Usuario : o.Remitente));
        // Una direccion guardada que no se pueda leer no debe tumbar el aviso para las demas.
        foreach (var d in destinatarios)
            if (MailboxAddress.TryParse(d, out var buzon)) mensaje.Bcc.Add(buzon);
        mensaje.Subject = "Gente 360: nueva cuenta de plataforma";
        mensaje.Body = new BodyBuilder { HtmlBody = html }.ToMessageBody();
        return mensaje;
    }

    /// <summary>Arma el mensaje (estatico para probarlo sin SMTP). Nombre y clave van codificados en HTML.</summary>
    public static MimeMessage Construir(CorreoOpciones o, string correo, string nombre, string clave)
    {
        static string H(string s) => System.Net.WebUtility.HtmlEncode(s);
        var enlace = EnlaceIngreso(o.UrlBase);
        var html =
            $"<p>Hola, {H(nombre)}:</p>" +
            "<p>Se cre\u00f3 su cuenta de plataforma en Gente 360. Su clave temporal es:</p>" +
            $"<p style=\"font-family:monospace;font-size:16px\">{H(clave)}</p>" +
            "<p>Debe cambiarla en su primer ingreso. Nadie m\u00e1s la recibi\u00f3: no la comparta. Si no puede ingresar " +
            "con ella, la creaci\u00f3n no se complet\u00f3.</p>" +
            (enlace is null ? "" : $"<p><a href=\"{H(enlace)}\">Ingresar a Gente 360</a></p>");

        var mensaje = new MimeMessage();
        mensaje.From.Add(MailboxAddress.Parse(string.IsNullOrWhiteSpace(o.Remitente) ? o.Usuario : o.Remitente));
        mensaje.To.Add(MailboxAddress.Parse(correo));
        mensaje.Subject = "Gente 360: su cuenta de plataforma";
        mensaje.Body = new BodyBuilder { HtmlBody = html }.ToMessageBody();
        return mensaje;
    }

    private static string? EnlaceIngreso(string? urlBase) =>
        string.IsNullOrWhiteSpace(urlBase) ? null : urlBase.TrimEnd('/') + "/login";
}
