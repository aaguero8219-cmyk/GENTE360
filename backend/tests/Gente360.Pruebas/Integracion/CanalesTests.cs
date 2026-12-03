using System.Net;
using System.Security.Cryptography;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Notificaciones.Canales;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WebPush;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Logica de armado/mapeo de los canales REALES (MailKit/WebPush) sin tocar servidores: el correo se arma con un
/// MimeMessage (sin conectar SMTP); el push se envia contra un transporte HTTP falso que responde 410 para
/// ejercitar la expiracion de suscripciones. Config ausente -> Omitida (nunca falla el arranque ni la entrega).
/// </summary>
public class CanalesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    // ---- CanalCorreo: armado ----

    [Fact]
    public void Correo_arma_asunto_igual_al_titulo_y_enlace_absoluto()
    {
        var o = new CorreoOpciones { Host = "smtp.test", Remitente = "notis@gente360.test", UrlBase = "https://g360.test/" };
        var n = new Notificacion { Titulo = "Tu solicitud fue aprobada", Cuerpo = "Detalle", Ruta = "/mis-solicitudes/9" };

        var msg = CanalCorreo.Construir(o, "persona@correo.test", n);

        Assert.Equal("Tu solicitud fue aprobada", msg.Subject);
        Assert.Contains("persona@correo.test", msg.To.ToString());
        Assert.Contains("notis@gente360.test", msg.From.ToString());
        Assert.Contains("https://g360.test/mis-solicitudes/9", msg.HtmlBody);
    }

    [Fact]
    public void Correo_enlace_absoluto_sin_base_queda_relativo()
    {
        Assert.Equal("/x", CanalCorreo.EnlaceAbsoluto("", "/x"));
        Assert.Equal("https://b.test/x", CanalCorreo.EnlaceAbsoluto("https://b.test", "/x"));
        Assert.Equal("https://b.test/x", CanalCorreo.EnlaceAbsoluto("https://b.test/", "x"));
    }

    [Fact]
    public async Task Correo_sin_host_configurado_se_omite()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ca-correo-omite");
        var uid = await d.Usuario(inst, "u@ca-correo-omite.test");
        await using var db = App(inst);
        var canal = new CanalCorreo(db, Options.Create(new CorreoOpciones { Host = "" }), NullLogger<CanalCorreo>.Instance);
        var n = new Notificacion { UsuarioId = uid, Titulo = "t", Cuerpo = "c", Ruta = "/portal" };

        Assert.Equal(ResultadoEnvio.Omitida, await canal.EnviarAsync(inst, n, default));
    }

    // ---- CanalPush: config y expiracion ----

    [Fact]
    public async Task Push_sin_vapid_se_omite()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ca-push-omite");
        var uid = await d.Usuario(inst, "u@ca-push-omite.test");
        await using var db = App(inst);
        var canal = new CanalPush(new SuscripcionPushRepositorio(db),
            Options.Create(new VapidOpciones()), NullLogger<CanalPush>.Instance);
        var n = new Notificacion { UsuarioId = uid, Titulo = "t", Cuerpo = "c", Ruta = "/portal" };

        Assert.Equal(ResultadoEnvio.Omitida, await canal.EnviarAsync(inst, n, default));
    }

    [Fact]
    public async Task Push_con_410_desactiva_la_suscripcion_y_reporta_expirada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ca-push-410");
        var uid = await d.Usuario(inst, "u@ca-push-410.test");
        await SembrarSuscripcion(d, inst, uid, "https://push.test/s-410");

        var vapid = VapidHelper.GenerateVapidKeys();
        var opc = Options.Create(new VapidOpciones
        {
            Sujeto = "mailto:notis@gente360.test", ClavePublica = vapid.PublicKey, ClavePrivada = vapid.PrivateKey,
        });
        using var http = new HttpClient(new HandlerFijo(HttpStatusCode.Gone));

        await using var db = App(inst);
        var canal = new CanalPush(new SuscripcionPushRepositorio(db), opc, NullLogger<CanalPush>.Instance, http);
        var n = new Notificacion { UsuarioId = uid, Titulo = "t", Cuerpo = "c", Ruta = "/portal" };

        var r = await canal.EnviarAsync(inst, n, default);

        Assert.Equal(ResultadoEnvio.SuscripcionExpirada, r);
        await using var db2 = App(inst);
        var sub = await db2.SuscripcionesPush.AsNoTracking().FirstAsync(x => x.InstitucionId == inst && x.UsuarioId == uid);
        Assert.False(sub.Activa); // la 410 la desactivo
    }

    private async Task SembrarSuscripcion(DatosTenant d, long inst, long uid, string endpoint)
    {
        await using var db = d.Admin();
        db.SuscripcionesPush.Add(new SuscripcionPush
        {
            InstitucionId = inst, UsuarioId = uid, Endpoint = endpoint,
            ClaveP256dh = ClavePublicaP256(), ClaveAuth = B64Url(RandomNumberGenerator.GetBytes(16)),
            Agente = "prueba", Activa = true, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Clave publica P-256 en formato de punto sin comprimir (0x04||X||Y), base64url: lo que manda el navegador.</summary>
    private static string ClavePublicaP256()
    {
        using var ec = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var q = ec.ExportParameters(false).Q;
        var pub = new byte[65];
        pub[0] = 0x04;
        Array.Copy(q.X!, 0, pub, 1, 32);
        Array.Copy(q.Y!, 0, pub, 33, 32);
        return B64Url(pub);
    }

    private static string B64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class HandlerFijo(HttpStatusCode code) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(code));
    }
}
