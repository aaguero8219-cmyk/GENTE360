using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class InstitucionActualTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Usuario_no_admin_lee_la_institucion_con_terminologia_y_marca()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("act-uno");
        await using (var db = datos.Admin())
            await db.Instituciones.Where(i => i.Id == inst).ExecuteUpdateAsync(b => b
                .SetProperty(i => i.TerminologiaJson, "{\"persona\":\"Colaborador\"}")
                .SetProperty(i => i.MarcaJson, "{\"colorPrimario\":\"#112233\"}")
                .SetProperty(i => i.ModulosJson, "[\"expediente\"]"));
        var u = await datos.Usuario(inst, "lector@act.test"); // sin rol admin ni permisos
        var c = datos.Cliente(u, inst);

        var r = await c.GetAsync("/me/institucion");
        var cuerpo = await r.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("act-uno", cuerpo.GetProperty("nombre").GetString());
        Assert.Equal("Publico", cuerpo.GetProperty("tipo").GetString());
        Assert.Equal("act-uno", cuerpo.GetProperty("codigo").GetString());
        Assert.Equal("Colaborador", JsonDocument.Parse(cuerpo.GetProperty("terminologiaJson").GetString()!).RootElement.GetProperty("persona").GetString());
        Assert.Equal("#112233", JsonDocument.Parse(cuerpo.GetProperty("marcaJson").GetString()!).RootElement.GetProperty("colorPrimario").GetString());
        Assert.Equal("[\"expediente\"]", cuerpo.GetProperty("modulosJson").GetString());
    }

    [Fact]
    public async Task Cada_usuario_solo_ve_su_propia_institucion()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("act-a");
        var b = await datos.Institucion("act-b");
        var cb = datos.Cliente(await datos.Usuario(b, "u@actb.test"), b);

        var cuerpo = await cb.GetFromJsonAsync<JsonElement>("/me/institucion");

        Assert.Equal("act-b", cuerpo.GetProperty("nombre").GetString());
        Assert.NotEqual(a, b);
    }

    [Fact]
    public async Task Sin_token_es_401_y_admin_de_plataforma_recibe_204()
    {
        var datos = new DatosTenant(pg);
        var anonimo = new FabricaApi(pg.CadenaApp).CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/me/institucion")).StatusCode);

        var plat = new FabricaApi(pg.CadenaApp).CreateClient();
        plat.DefaultRequestHeaders.Add("X-Usuario", "admin");
        plat.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        Assert.Equal(HttpStatusCode.NoContent, (await plat.GetAsync("/me/institucion")).StatusCode);
    }
}
