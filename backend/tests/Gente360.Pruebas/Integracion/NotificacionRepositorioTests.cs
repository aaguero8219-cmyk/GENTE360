using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Repositorios de notificaciones ejercidos con el rol de la app (RLS real): idempotencia por clave_dedup,
/// lectura/marcado por usuario, cola de entregas, suscripciones push por endpoint, cursor y aislamiento
/// entre instituciones (doble barrera).
/// </summary>
public class NotificacionRepositorioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static Notificacion Nueva(long inst, long usuario, string clave) => new()
    {
        InstitucionId = inst, UsuarioId = usuario, Tipo = "evt", Severidad = SeveridadNotificacion.Info,
        Titulo = "T", Cuerpo = "C", Ruta = "/x", ClaveDedup = clave, FechaCreacion = DateTimeOffset.UtcNow,
    };

    private Gente360DbContext App(long inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CrearSiAusente_inserta_la_primera_vez_y_no_duplica_con_la_misma_clave()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("nr-dedup");
        var u = await d.Usuario(inst, "u@nr-dedup.test");
        await using var db = App(inst);
        var repo = new NotificacionRepositorio(db);

        Assert.True(await repo.CrearSiAusenteAsync(inst, Nueva(inst, u, "evt:1")));
        await using var db2 = App(inst);
        Assert.False(await new NotificacionRepositorio(db2).CrearSiAusenteAsync(inst, Nueva(inst, u, "evt:1")));

        await using var db3 = App(inst);
        var (items, total) = await new NotificacionRepositorio(db3).MiasAsync(inst, u, false, 1, 20);
        Assert.Equal(1, total);
        Assert.Single(items);
    }

    [Fact]
    public async Task Mias_y_conteo_solo_ven_las_del_usuario_y_paginan()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("nr-mias");
        var u1 = await d.Usuario(inst, "u1@nr-mias.test");
        var u2 = await d.Usuario(inst, "u2@nr-mias.test");
        await using var db = App(inst);
        var repo = new NotificacionRepositorio(db);
        await repo.CrearSiAusenteAsync(inst, Nueva(inst, u1, "a"));
        await repo.CrearSiAusenteAsync(inst, Nueva(inst, u1, "b"));
        await repo.CrearSiAusenteAsync(inst, Nueva(inst, u1, "c"));
        await repo.CrearSiAusenteAsync(inst, Nueva(inst, u2, "d"));

        Assert.Equal(3, await repo.ConteoNoLeidasAsync(inst, u1));
        Assert.Equal(1, await repo.ConteoNoLeidasAsync(inst, u2));
        var (pag1, total) = await repo.MiasAsync(inst, u1, false, 1, 2);
        Assert.Equal(3, total);
        Assert.Equal(2, pag1.Count);
        Assert.All(pag1, n => Assert.Equal(u1, n.UsuarioId));
        var (pag2, _) = await repo.MiasAsync(inst, u1, false, 2, 2);
        Assert.Single(pag2);
    }

    [Fact]
    public async Task MarcarLeida_fija_leida_y_fecha_y_es_falso_para_otro_usuario_u_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("nr-leida-a");
        var b = await d.Institucion("nr-leida-b");
        var ua = await d.Usuario(a, "u@nr-leida-a.test");
        var ua2 = await d.Usuario(a, "u2@nr-leida-a.test");
        var ub = await d.Usuario(b, "u@nr-leida-b.test");
        await using var dbA = App(a);
        var repoA = new NotificacionRepositorio(dbA);
        await repoA.CrearSiAusenteAsync(a, Nueva(a, ua, "x"));
        var id = (await repoA.MiasAsync(a, ua, false, 1, 10)).Items.Single().Id;

        Assert.False(await repoA.MarcarLeidaAsync(a, ua2, id, Ahora)); // otra persona
        await using var dbB = App(b);
        Assert.False(await new NotificacionRepositorio(dbB).MarcarLeidaAsync(b, ub, id, Ahora)); // otra institucion
        Assert.Equal(1, await repoA.ConteoNoLeidasAsync(a, ua));

        Assert.True(await repoA.MarcarLeidaAsync(a, ua, id, Ahora));
        await using var chk = d.Admin();
        var n = await chk.Notificaciones.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.True(n.Leida);
        Assert.Equal(Ahora, n.FechaLeida);
        Assert.Equal(0, await repoA.ConteoNoLeidasAsync(a, ua));
        Assert.Empty((await repoA.MiasAsync(a, ua, true, 1, 10)).Items);
    }

    [Fact]
    public async Task LeerTodas_marca_el_resto_solo_del_usuario()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("nr-todas");
        var u1 = await d.Usuario(inst, "u1@nr-todas.test");
        var u2 = await d.Usuario(inst, "u2@nr-todas.test");
        await using var db = App(inst);
        var repo = new NotificacionRepositorio(db);
        await repo.CrearSiAusenteAsync(inst, Nueva(inst, u1, "a"));
        await repo.CrearSiAusenteAsync(inst, Nueva(inst, u1, "b"));
        await repo.CrearSiAusenteAsync(inst, Nueva(inst, u2, "c"));

        Assert.Equal(2, await repo.LeerTodasAsync(inst, u1, Ahora));
        Assert.Equal(0, await repo.ConteoNoLeidasAsync(inst, u1));
        Assert.Equal(1, await repo.ConteoNoLeidasAsync(inst, u2));
        Assert.Equal(0, await repo.LeerTodasAsync(inst, u1, Ahora));
    }

    [Fact]
    public async Task Encolar_crea_una_entrega_pendiente_por_canal_y_actualizar_la_saca_de_pendientes()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("nr-entrega");
        var u = await d.Usuario(inst, "u@nr-entrega.test");
        await using var db = App(inst);
        var notifs = new NotificacionRepositorio(db);
        await notifs.CrearSiAusenteAsync(inst, Nueva(inst, u, "e"));
        var nid = (await notifs.MiasAsync(inst, u, false, 1, 10)).Items.Single().Id;

        var repo = new EntregaRepositorio(db);
        await repo.EncolarAsync(inst, nid, [CanalEntrega.Correo, CanalEntrega.Push]);
        var pend = await repo.PendientesAsync(inst, 10);
        Assert.Equal(2, pend.Count);
        Assert.All(pend, e => { Assert.Equal(EstadoEntrega.Pendiente, e.Estado); Assert.Equal(0, e.Intentos); });
        Assert.Single(await repo.PendientesAsync(inst, 1));

        var primera = pend[0];
        primera.Estado = EstadoEntrega.Enviada;
        primera.Intentos = 1;
        primera.FechaEnvio = Ahora;
        await repo.ActualizarEntregaAsync(inst, primera);
        Assert.Single(await repo.PendientesAsync(inst, 10));
    }

    [Fact]
    public async Task Push_guardar_es_idempotente_por_endpoint_y_desactivar_la_saca_de_activas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("nr-push");
        var u = await d.Usuario(inst, "u@nr-push.test");
        SuscripcionPush S(string p256) => new()
        {
            InstitucionId = inst, UsuarioId = u, Endpoint = "https://push/ep", ClaveP256dh = p256, ClaveAuth = "auth",
            Agente = "ua", Activa = true, FechaCreacion = DateTimeOffset.UtcNow,
        };
        await using var db = App(inst);
        var repo = new SuscripcionPushRepositorio(db);

        await repo.GuardarAsync(inst, S("k1"));
        await using var db2 = App(inst);
        await new SuscripcionPushRepositorio(db2).GuardarAsync(inst, S("k2"));
        var activas = await repo.ActivasDeUsuarioAsync(inst, u);
        Assert.Single(activas);
        Assert.Equal("k2", activas[0].ClaveP256dh);

        await repo.DesactivarAsync(inst, u, "https://push/ep");
        Assert.Empty(await repo.ActivasDeUsuarioAsync(inst, u));
        await repo.GuardarAsync(inst, S("k3")); // reactiva
        Assert.Single(await repo.ActivasDeUsuarioAsync(inst, u));
    }

    [Fact]
    public async Task Cursor_se_crea_en_cero_y_se_guarda()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("nr-cursor");
        await using var db = App(inst);
        var repo = new CursorNotificacionRepositorio(db);
        var c = await repo.ObtenerOCrearAsync(inst);
        Assert.Equal(0, c.UltimaBitacoraId);
        Assert.Equal(inst, c.InstitucionId);

        c.UltimaBitacoraId = 42;
        c.FechaDigest = new DateOnly(2026, 12, 2);
        await repo.GuardarCursorAsync(inst, c);
        await using var db2 = App(inst);
        var otra = await new CursorNotificacionRepositorio(db2).ObtenerOCrearAsync(inst);
        Assert.Equal(42, otra.UltimaBitacoraId);
        Assert.Equal(new DateOnly(2026, 12, 2), otra.FechaDigest);
    }

    [Fact]
    public async Task Aislamiento_los_repos_de_una_institucion_no_ven_filas_de_otra()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("nr-aisla-a");
        var b = await d.Institucion("nr-aisla-b");
        var ua = await d.Usuario(a, "u@nr-aisla-a.test");
        await using var dbA = App(a);
        await new NotificacionRepositorio(dbA).CrearSiAusenteAsync(a, Nueva(a, ua, "k"));
        await new SuscripcionPushRepositorio(dbA).GuardarAsync(a, new SuscripcionPush
        {
            InstitucionId = a, UsuarioId = ua, Endpoint = "https://push/aisla", ClaveP256dh = "p", ClaveAuth = "a", Activa = true, FechaCreacion = DateTimeOffset.UtcNow,
        });

        await using var dbB = App(b);
        var repoB = new NotificacionRepositorio(dbB);
        Assert.Equal(0, await repoB.ConteoNoLeidasAsync(b, ua));
        Assert.Empty((await repoB.MiasAsync(b, ua, false, 1, 10)).Items);
        Assert.Empty(await new SuscripcionPushRepositorio(dbB).ActivasDeUsuarioAsync(b, ua));
        Assert.Empty(await new EntregaRepositorio(dbB).PendientesAsync(b, 10));
        // Pidiendo con el id de A desde el contexto de B (RLS) tampoco se ve nada.
        Assert.Empty((await repoB.MiasAsync(a, ua, false, 1, 10)).Items);
    }

    [Fact]
    public async Task IdsActivas_enumera_las_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("nr-ids-a");
        var b = await d.Institucion("nr-ids-b");
        await using var db = d.Admin();
        var ids = await new RepositorioInstituciones(db).IdsActivasAsync();
        Assert.Contains(a, ids);
        Assert.Contains(b, ids);
    }
}
