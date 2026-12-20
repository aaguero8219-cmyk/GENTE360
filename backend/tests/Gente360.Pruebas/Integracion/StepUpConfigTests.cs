using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class StepUpConfigTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/aprobaciones/config/step-up";
    private record Dto(string? Modo);

    private async Task<(HttpClient C, long Inst, long U, DatosTenant D)> Entorno(string codigo, bool admin = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await d.Usuario(inst, "a@" + codigo + ".test", admin: admin);
        return (d.Cliente(u, inst), inst, u, d);
    }

    [Fact]
    public async Task Get_sin_fila_devuelve_Clave()
    {
        var (c, _, _, _) = await Entorno("su-def");
        Assert.Equal("Clave", (await c.GetFromJsonAsync<Dto>(Ruta))!.Modo);
    }

    [Fact]
    public async Task Put_persiste_y_se_relee()
    {
        var (c, _, _, _) = await Entorno("su-put");
        var r = await c.PutAsJsonAsync(Ruta, new Dto("ClaveOTotp"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("ClaveOTotp", (await c.GetFromJsonAsync<Dto>(Ruta))!.Modo);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync(Ruta, new Dto("Clave"))).StatusCode);
        Assert.Equal("Clave", (await c.GetFromJsonAsync<Dto>(Ruta))!.Modo);
    }

    [Fact]
    public async Task Get_sin_admin_es_200_lectura_autenticada()
    {
        var (c, _, _, _) = await Entorno("su-get-na", admin: false);
        var r = await c.GetAsync(Ruta);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Clave", (await r.Content.ReadFromJsonAsync<Dto>())!.Modo);
    }

    [Fact]
    public async Task Put_sin_admin_es_403()
    {
        var (c, _, _, _) = await Entorno("su-403", admin: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(Ruta, new Dto("ClaveOTotp"))).StatusCode);
    }

    [Fact]
    public async Task Put_con_modo_invalido_es_400()
    {
        var (c, _, _, _) = await Entorno("su-400");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta, new Dto("Otro"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(Ruta, new Dto("7"))).StatusCode);
    }

    [Fact]
    public async Task Put_registra_bitacora()
    {
        var (c, inst, _, d) = await Entorno("su-bit");
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync(Ruta, new Dto("ClaveOTotp"))).StatusCode);
        await using var db = d.Admin();
        Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "parametros_step_up_guardado"));
    }
}
