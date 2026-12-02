using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using static Gente360.Pruebas.Integracion.NombramientosTests;

namespace Gente360.Pruebas.Integracion;

public class CeseTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static object Cese(string fecha, string motivo = "Renuncia", string accion = "AP-CESE-1") =>
        new { motivo, fecha, numeroAccionPersonal = accion };

    [Fact]
    public async Task Cese_cierra_nombramiento_vigente_y_pasa_a_pasivo()
    {
        var (datos, inst, c, p) = await Entorno(pg, "ces-ok");
        await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: await SembrarPlaza(datos, inst, "P-CES-OK")));

        var r = await c.PostAsJsonAsync($"/personas/{p}/cese", Cese("2025-03-31"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);

        var persona = await c.GetFromJsonAsync<System.Text.Json.JsonElement>($"/personas/{p}");
        Assert.Equal("Pasivo", persona.GetProperty("estado").GetString());
        var lista = await c.GetFromJsonAsync<List<NombramientoDto>>($"/personas/{p}/nombramientos");
        Assert.Equal(new DateOnly(2025, 3, 31), Assert.Single(lista!).VigenciaHasta);
        // sigue siendo historia: se puede consultar a una fecha anterior al cese
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/personas/{p}/nombramientos/vigente?fecha=2024-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{p}/nombramientos/vigente?fecha=2025-03-31")).StatusCode);

        await using var db = datos.Admin();
        Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "persona_cese" && b.EntidadId == p.ToString()));
    }

    [Fact]
    public async Task Cese_registra_motivo_fecha_y_accion()
    {
        var (datos, inst, c, p) = await Entorno(pg, "ces-reg");
        await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: await SembrarPlaza(datos, inst, "P-CES-REG")));

        var r = await c.PostAsJsonAsync($"/personas/{p}/cese", Cese("2025-03-31", "Pension", "AP-77"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);

        await using var db = datos.Admin();
        var cese = await db.Ceses.SingleAsync(x => x.InstitucionId == inst && x.PersonaId == p);
        Assert.Equal("Pension", cese.Motivo);
        Assert.Equal(new DateOnly(2025, 3, 31), cese.Fecha);
        Assert.Equal("AP-77", cese.NumeroAccionPersonal);
    }

    [Fact]
    public async Task Cese_rechaza_casos_invalidos_y_no_se_repite()
    {
        var (datos, inst, c, p) = await Entorno(pg, "ces-inv");
        // sin nombramiento vigente
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{p}/cese", Cese("2025-03-31"))).StatusCode);
        await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: await SembrarPlaza(datos, inst, "P-CES-INV")));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/cese", Cese("2025-03-31", " "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/cese", Cese("2020-01-01"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync("/personas/999999/cese", Cese("2025-03-31"))).StatusCode);

        var lector = datos.Cliente(await datos.Usuario(inst, "lee@ces-inv.test", permisos: [("personas", "ver")]), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.PostAsJsonAsync($"/personas/{p}/cese", Cese("2025-03-31"))).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/cese", Cese("2025-03-31"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{p}/cese", Cese("2025-04-30"))).StatusCode);
        await using var db = datos.Admin();
        Assert.Equal(1, await db.Ceses.CountAsync(x => x.PersonaId == p));
    }
}
