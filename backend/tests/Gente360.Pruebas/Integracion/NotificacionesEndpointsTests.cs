using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Notificaciones;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class NotificacionesEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record Item(long Id, string Tipo, string Severidad, string Titulo, string Cuerpo, string Ruta, bool Leida);
    private record PaginaDto(List<Item> Items, int Total, int Pagina, int Tamano);
    private record Conteo(int NoLeidas);
    private record MarcadasDto(int Marcadas);
    private record Clave(string ClavePublica);

    private async Task<long> Sembrar(long inst, long usuario, string clave, bool leida = false)
    {
        await using var db = new DatosTenant(pg).Admin();
        var n = new Notificacion
        {
            InstitucionId = inst, UsuarioId = usuario, Tipo = "evt", Severidad = SeveridadNotificacion.Aviso,
            Titulo = "T-" + clave, Cuerpo = "C", Ruta = "/x", ClaveDedup = clave, Leida = leida,
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Notificaciones.Add(n);
        await db.SaveChangesAsync();
        return n.Id;
    }

    private async Task<(DatosTenant D, long Inst, long U, HttpClient C)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        // Sin persona ligada a proposito: las notificaciones son del usuario, no de la persona.
        var u = await d.UsuarioPoblacion(inst, "yo@" + codigo + ".test", null);
        return (d, inst, u, d.Cliente(u, inst));
    }

    [Fact]
    public async Task Lista_solo_las_mias_y_pagina()
    {
        var (d, inst, u, c) = await Entorno("ne-lista");
        var otro = await d.Usuario(inst, "otro@ne-lista.test");
        await Sembrar(inst, u, "a"); await Sembrar(inst, u, "b"); await Sembrar(inst, u, "c");
        await Sembrar(inst, otro, "z");

        var p1 = (await c.GetFromJsonAsync<PaginaDto>("/me/notificaciones?pagina=1&tamano=2"))!;
        var p2 = (await c.GetFromJsonAsync<PaginaDto>("/me/notificaciones?pagina=2&tamano=2"))!;

        Assert.Equal(3, p1.Total);
        Assert.Equal(2, p1.Items.Count);
        Assert.Single(p2.Items);
        Assert.DoesNotContain(p1.Items.Concat(p2.Items), i => i.Titulo == "T-z");
        Assert.All(p1.Items, i => Assert.Equal("Aviso", i.Severidad));
    }

    [Fact]
    public async Task Filtra_solo_no_leidas_y_cuenta()
    {
        var (_, inst, u, c) = await Entorno("ne-conteo");
        await Sembrar(inst, u, "a"); await Sembrar(inst, u, "b", leida: true);

        var todas = (await c.GetFromJsonAsync<PaginaDto>("/me/notificaciones"))!;
        var nol = (await c.GetFromJsonAsync<PaginaDto>("/me/notificaciones?soloNoLeidas=true"))!;
        var conteo = (await c.GetFromJsonAsync<Conteo>("/me/notificaciones/conteo"))!;

        Assert.Equal(2, todas.Total);
        Assert.Single(nol.Items);
        Assert.Equal(1, conteo.NoLeidas);
    }

    [Fact]
    public async Task Marca_la_mia_leida_y_da_404_para_ajena_o_de_otra_institucion()
    {
        var (d, inst, u, c) = await Entorno("ne-leida");
        var otro = await d.Usuario(inst, "otro@ne-leida.test");
        var instB = await d.Institucion("ne-leida-b");
        var ub = await d.Usuario(instB, "b@ne-leida.test");
        var mia = await Sembrar(inst, u, "m");
        var ajena = await Sembrar(inst, otro, "a");
        var deB = await Sembrar(instB, ub, "b");

        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"/me/notificaciones/{mia}/leida", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/me/notificaciones/{ajena}/leida", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/me/notificaciones/{deB}/leida", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync("/me/notificaciones/999999999/leida", null)).StatusCode);

        await using var db = d.Admin();
        Assert.True((await db.Notificaciones.SingleAsync(n => n.Id == mia)).Leida);
        Assert.NotNull((await db.Notificaciones.SingleAsync(n => n.Id == mia)).FechaLeida);
        Assert.False((await db.Notificaciones.SingleAsync(n => n.Id == ajena)).Leida);
        Assert.False((await db.Notificaciones.SingleAsync(n => n.Id == deB)).Leida);
    }

    [Fact]
    public async Task Leer_todas_marca_solo_las_mias()
    {
        var (d, inst, u, c) = await Entorno("ne-todas");
        var otro = await d.Usuario(inst, "otro@ne-todas.test");
        await Sembrar(inst, u, "a"); await Sembrar(inst, u, "b"); await Sembrar(inst, u, "c", leida: true);
        var ajena = await Sembrar(inst, otro, "z");

        var r = await c.PostAsync("/me/notificaciones/leer-todas", null);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(2, (await r.Content.ReadFromJsonAsync<MarcadasDto>())!.Marcadas);
        Assert.Equal(0, (await c.GetFromJsonAsync<Conteo>("/me/notificaciones/conteo"))!.NoLeidas);
        await using var db = d.Admin();
        Assert.False((await db.Notificaciones.SingleAsync(n => n.Id == ajena)).Leida);
    }

    [Fact]
    public async Task Clave_publica_sin_VAPID_es_204()
    {
        var (_, _, _, c) = await Entorno("ne-vapid-no");
        Assert.Equal(HttpStatusCode.NoContent, (await c.GetAsync("/me/push/clave-publica")).StatusCode);
    }

    [Fact]
    public async Task Clave_publica_con_VAPID_devuelve_la_publica_y_nunca_la_privada()
    {
        var (d, inst, u, _) = await Entorno("ne-vapid-si");
        var fabrica = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Vapid:ClavePublica"] = "PUB-123", ["Vapid:ClavePrivada"] = "PRIV-SECRETA", ["Vapid:Sujeto"] = "mailto:ti@x.test",
            })));
        var c = fabrica.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", u.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());

        var r = await c.GetAsync("/me/push/clave-publica");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cuerpo = await r.Content.ReadAsStringAsync();
        Assert.Equal("PUB-123", System.Text.Json.JsonSerializer.Deserialize<Clave>(cuerpo, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.ClavePublica);
        Assert.DoesNotContain("PRIV", cuerpo);
    }

    [Fact]
    public async Task Suscripcion_es_idempotente_y_se_desactiva()
    {
        var (d, inst, u, c) = await Entorno("ne-push");
        var cuerpo = new { endpoint = "https://push.test/abc", claveP256dh = "k1", claveAuth = "a1", agente = "Firefox" };

        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/me/push/suscripcion", cuerpo)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await c.PostAsJsonAsync("/me/push/suscripcion", new { endpoint = "https://push.test/abc", claveP256dh = "k2", claveAuth = "a2" })).StatusCode);

        await using (var db = d.Admin())
        {
            var s = await db.SuscripcionesPush.Where(x => x.UsuarioId == u).ToListAsync();
            Assert.Single(s);
            Assert.True(s[0].Activa);
            Assert.Equal("k2", s[0].ClaveP256dh);
        }

        var del = new HttpRequestMessage(HttpMethod.Delete, "/me/push/suscripcion") { Content = JsonContent.Create(new { endpoint = "https://push.test/abc" }) };
        Assert.Equal(HttpStatusCode.NoContent, (await c.SendAsync(del)).StatusCode);
        await using var db2 = d.Admin();
        Assert.False((await db2.SuscripcionesPush.SingleAsync(x => x.UsuarioId == u)).Activa);
    }

    [Fact]
    public async Task Suscripcion_incompleta_es_400()
    {
        var (_, _, _, c) = await Entorno("ne-push-400");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/push/suscripcion", new { endpoint = "https://x" })).StatusCode);
    }

    [Fact]
    public async Task Suscripcion_con_endpoint_absurdamente_largo_es_400()
    {
        var (_, _, _, c) = await Entorno("ne-push-largo");
        var endpoint = "https://push.test/" + new string('x', 2100); // > 2048
        var r = await c.PostAsJsonAsync("/me/push/suscripcion", new { endpoint, claveP256dh = "k", claveAuth = "a" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Suscripcion_recorta_el_agente_a_200_caracteres()
    {
        var (d, inst, u, c) = await Entorno("ne-push-agente");
        var agente = new string('A', 500); // agente mapea a varchar(200): un valor largo romperia con 500 sin el recorte
        var r = await c.PostAsJsonAsync("/me/push/suscripcion",
            new { endpoint = "https://push.test/ag", claveP256dh = "k", claveAuth = "a", agente });
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        await using var db = d.Admin();
        var s = await db.SuscripcionesPush.SingleAsync(x => x.UsuarioId == u);
        Assert.Equal(200, s.Agente!.Length);
    }

    [Fact]
    public async Task Sin_sesion_es_401()
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/me/notificaciones")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/me/notificaciones/conteo")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsync("/me/notificaciones/1/leida", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsync("/me/notificaciones/leer-todas", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/me/push/clave-publica")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/me/push/suscripcion", new { endpoint = "e" })).StatusCode);
    }
}
