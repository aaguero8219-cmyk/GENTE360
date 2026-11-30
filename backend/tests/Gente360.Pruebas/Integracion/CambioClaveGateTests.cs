using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Gente360.Pruebas.Integracion;

/// <summary>Gate 409 mientras DebeCambiarClave, y POST /me/clave para salir de el.</summary>
public class CambioClaveGateTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Clave = "Clave-Segura-123";
    private const string Nueva = "Otra-Clave-Nueva-456";
    private record LoginResp(bool RequiereMfa, string? Reto, string? Token);
    private record TokenResp(string Token);

    private async Task<(HttpClient Cliente, FabricaApiJwt Fabrica, DatosTenant Datos, long Uid)> Preparar(string codigo)
    {
        var correo = $"u@{codigo}.test";
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var uid = await datos.Usuario(inst, correo, admin: true);
        await using (var db = datos.Admin())
            await db.Usuarios.Where(u => u.Id == uid).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.ContrasenaHash, HashContrasena.Hash(Clave))
                .SetProperty(u => u.DebeCambiarClave, true));
        var fabrica = new FabricaApiJwt(pg.CadenaApp);
        var c = fabrica.CreateClient();
        var r = await c.PostAsJsonAsync("/auth/login", new { correo, contrasena = Clave, codigoInstitucion = codigo });
        r.EnsureSuccessStatusCode();
        var token = (await r.Content.ReadFromJsonAsync<LoginResp>())!.Token!;
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (c, fabrica, datos, uid);
    }

    [Fact]
    public async Task Endpoint_protegido_con_bandera_responde_409_con_codigo()
    {
        var (c, f, _, _) = await Preparar("gate-a");
        using var _f = f;

        var r = await c.GetAsync("/usuarios");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        Assert.Equal("cambio_clave_requerido", doc.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Salud_sigue_respondiendo_200_con_bandera()
    {
        var (c, f, _, _) = await Preparar("gate-b");
        using var _f = f;

        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/salud")).StatusCode);
    }

    [Fact]
    public async Task Cambiar_clave_devuelve_token_sin_claim_y_levanta_el_gate()
    {
        var (c, f, _, _) = await Preparar("gate-c");
        using var _f = f;

        var r = await c.PostAsJsonAsync("/me/clave", new { claveActual = Clave, claveNueva = Nueva });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var token = (await r.Content.ReadFromJsonAsync<TokenResp>())!.Token;
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token);
        Assert.False(jwt.TryGetPayloadValue<bool>("debe_cambiar_clave", out _));
        Assert.True(jwt.TryGetPayloadValue<string[]>("permisos", out var permisos) && permisos.Length > 0);
        Assert.NotEmpty(jwt.Claims.Where(x => x.Type == "role" || x.Type == "roles"));

        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/usuarios")).StatusCode);
    }

    [Fact]
    public async Task Clave_actual_incorrecta_es_400_no_401()
    {
        var (c, f, _, _) = await Preparar("gate-d");
        using var _f = f;

        var r = await c.PostAsJsonAsync("/me/clave", new { claveActual = "incorrecta-xyz", claveNueva = Nueva });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Clave_nueva_corta_es_400_y_no_cambia_nada()
    {
        var (c, f, datos, uid) = await Preparar("gate-e");
        using var _f = f;

        var r = await c.PostAsJsonAsync("/me/clave", new { claveActual = Clave, claveNueva = "corta" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        await using var db = datos.Admin();
        var u = await db.Usuarios.AsNoTracking().SingleAsync(x => x.Id == uid);
        Assert.True(u.DebeCambiarClave);
        Assert.True(HashContrasena.Verificar(Clave, u.ContrasenaHash));
    }
}
