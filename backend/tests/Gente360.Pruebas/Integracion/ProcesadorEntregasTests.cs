using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Notificaciones.Canales;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Procesador de la cola de entrega con canales FALSOS (no toca SMTP ni push reales). Verifica el mapeo
/// resultado-del-canal -> estado-de-la-entrega: Enviada (+fecha_envio), Omitida (no es fallo, no bloquea),
/// Fallida (intentos++, reintentable hasta el tope), y que una entrega que revienta no detiene a las demas.
/// Rol de la app (RLS real) + reloj falso.
/// </summary>
public class ProcesadorEntregasTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private ProcesadorEntregas Procesador(Gente360DbContext db, long inst, int topeReintentos, params ICanalEntrega[] canales)
    {
        var opc = Options.Create(new NotificacionesOpciones { TopeReintentos = topeReintentos });
        return new ProcesadorEntregas(db, new EntregaRepositorio(db), canales, opc,
            new FakeTimeProvider(Ahora), NullLogger<ProcesadorEntregas>.Instance);
    }

    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 14, 0, 0, TimeSpan.Zero);

    private async Task<int> Correr(long inst, int topeReintentos, params ICanalEntrega[] canales)
    {
        await using var db = App(inst);
        return await Procesador(db, inst, topeReintentos, canales).ProcesarEntregasAsync(inst, 50);
    }

    // ---- siembra con el contexto admin ----

    private static async Task<long> SembrarNotificacion(DatosTenant d, long inst, long usuarioId)
    {
        await using var db = d.Admin();
        var n = new Notificacion
        {
            InstitucionId = inst, UsuarioId = usuarioId, Tipo = "prueba", Severidad = SeveridadNotificacion.Info,
            Titulo = "Titulo", Cuerpo = "Cuerpo", Ruta = "/portal", ClaveDedup = "k-" + Guid.NewGuid().ToString("N"),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Notificaciones.Add(n);
        await db.SaveChangesAsync();
        return n.Id;
    }

    private static async Task<long> SembrarEntrega(DatosTenant d, long inst, long notificacionId, CanalEntrega canal)
    {
        await using var db = d.Admin();
        var e = new EntregaNotificacion
        {
            InstitucionId = inst, NotificacionId = notificacionId, Canal = canal,
            Estado = EstadoEntrega.Pendiente, Intentos = 0, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.EntregasNotificacion.Add(e);
        await db.SaveChangesAsync();
        return e.Id;
    }

    private static async Task<EntregaNotificacion> Entrega(DatosTenant d, long inst, long id)
    {
        await using var db = d.Admin();
        return await db.EntregasNotificacion.AsNoTracking().FirstAsync(x => x.InstitucionId == inst && x.Id == id);
    }

    [Fact]
    public async Task Correo_pendiente_con_canal_ok_queda_enviada_con_fecha()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("pe-ok");
        var uid = await d.Usuario(inst, "u@pe-ok.test");
        var nid = await SembrarNotificacion(d, inst, uid);
        var eid = await SembrarEntrega(d, inst, nid, CanalEntrega.Correo);
        var canal = new CanalFalso(CanalEntrega.Correo, _ => ResultadoEnvio.Enviada);

        var enviadas = await Correr(inst, 5, canal);

        Assert.Equal(1, enviadas);
        Assert.Equal(1, canal.Llamadas);
        var e = await Entrega(d, inst, eid);
        Assert.Equal(EstadoEntrega.Enviada, e.Estado);
        Assert.Equal(Ahora, e.FechaEnvio);
        Assert.Null(e.UltimoError);
    }

    [Fact]
    public async Task Canal_omitida_no_cuenta_como_fallo_ni_bloquea_las_demas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("pe-omite");
        var uid = await d.Usuario(inst, "u@pe-omite.test");
        var nid = await SembrarNotificacion(d, inst, uid);
        var eCorreo = await SembrarEntrega(d, inst, nid, CanalEntrega.Correo);
        var ePush = await SembrarEntrega(d, inst, nid, CanalEntrega.Push);
        var correo = new CanalFalso(CanalEntrega.Correo, _ => ResultadoEnvio.Omitida); // sin configurar
        var push = new CanalFalso(CanalEntrega.Push, _ => ResultadoEnvio.Enviada);

        var enviadas = await Correr(inst, 5, correo, push);

        Assert.Equal(1, enviadas); // solo la push cuenta
        var c = await Entrega(d, inst, eCorreo);
        Assert.Equal(EstadoEntrega.Omitida, c.Estado);
        Assert.Equal(0, c.Intentos); // omitida no es fallo
        var p = await Entrega(d, inst, ePush);
        Assert.Equal(EstadoEntrega.Enviada, p.Estado); // no la bloqueo la omitida
    }

    [Fact]
    public async Task Fallida_incrementa_intentos_y_se_reintenta_hasta_el_tope()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("pe-falla");
        var uid = await d.Usuario(inst, "u@pe-falla.test");
        var nid = await SembrarNotificacion(d, inst, uid);
        var eid = await SembrarEntrega(d, inst, nid, CanalEntrega.Correo);
        var canal = new CanalFalso(CanalEntrega.Correo, _ => ResultadoEnvio.Fallida);

        // Tope de reintentos = 2.
        Assert.Equal(0, await Correr(inst, 2, canal)); // intento 1
        var e1 = await Entrega(d, inst, eid);
        Assert.Equal(1, e1.Intentos);
        Assert.Equal(EstadoEntrega.Pendiente, e1.Estado); // sigue reintentable
        Assert.NotNull(e1.UltimoError);

        Assert.Equal(0, await Correr(inst, 2, canal)); // intento 2 -> alcanza el tope
        var e2 = await Entrega(d, inst, eid);
        Assert.Equal(2, e2.Intentos);
        Assert.Equal(EstadoEntrega.Fallida, e2.Estado); // en firme

        Assert.Equal(0, await Correr(inst, 2, canal)); // ya no es pendiente: no se vuelve a intentar
        var e3 = await Entrega(d, inst, eid);
        Assert.Equal(2, e3.Intentos);
    }

    [Fact]
    public async Task Un_canal_que_revienta_no_detiene_a_las_demas_entregas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("pe-revienta");
        var uid = await d.Usuario(inst, "u@pe-revienta.test");
        var nid = await SembrarNotificacion(d, inst, uid);
        var eCorreo = await SembrarEntrega(d, inst, nid, CanalEntrega.Correo);
        var ePush = await SembrarEntrega(d, inst, nid, CanalEntrega.Push);
        var correo = new CanalReventado(CanalEntrega.Correo);
        var push = new CanalFalso(CanalEntrega.Push, _ => ResultadoEnvio.Enviada);

        var enviadas = await Correr(inst, 5, correo, push);

        Assert.Equal(1, enviadas);
        var c = await Entrega(d, inst, eCorreo);
        Assert.Equal(1, c.Intentos); // el throw se trato como fallo reintentable
        Assert.Equal(EstadoEntrega.Pendiente, c.Estado);
        Assert.NotNull(c.UltimoError);
        var p = await Entrega(d, inst, ePush);
        Assert.Equal(EstadoEntrega.Enviada, p.Estado); // la push se entrego igual
    }

    // ---- dobles ----

    private sealed class CanalFalso(CanalEntrega canal, Func<Notificacion, ResultadoEnvio> responder) : ICanalEntrega
    {
        public int Llamadas { get; private set; }
        public CanalEntrega Canal => canal;
        public Task<ResultadoEnvio> EnviarAsync(long inst, Notificacion n, CancellationToken ct)
        {
            Llamadas++;
            return Task.FromResult(responder(n));
        }
    }

    private sealed class CanalReventado(CanalEntrega canal) : ICanalEntrega
    {
        public CanalEntrega Canal => canal;
        public Task<ResultadoEnvio> EnviarAsync(long inst, Notificacion n, CancellationToken ct) =>
            throw new InvalidOperationException("boom");
    }

    /// <summary>TimeProvider falso minimal (fija el "ahora" para asertar fecha_envio).</summary>
    private sealed class FakeTimeProvider(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }
}
