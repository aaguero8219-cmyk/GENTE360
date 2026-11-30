using System.Net.Http.Json;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Gente360.Pruebas.Integracion;

/// <summary>El JWT lleva el claim debe_cambiar_clave solo cuando el usuario tiene la bandera.</summary>
public class CambioClaveClaimTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Clave = "Clave-Segura-123";
    private record LoginResp(bool RequiereMfa, string? Reto, string? Token);

    private async Task<JsonWebToken> Login(string codigo, string correo, bool debeCambiar)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var uid = await datos.Usuario(inst, correo, admin: true);
        await using (var db = datos.Admin())
            await db.Usuarios.Where(u => u.Id == uid).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.ContrasenaHash, HashContrasena.Hash(Clave))
                .SetProperty(u => u.DebeCambiarClave, debeCambiar));
        using var fabrica = new FabricaApiJwt(pg.CadenaApp);
        var r = await fabrica.CreateClient().PostAsJsonAsync("/auth/login",
            new { correo, contrasena = Clave, codigoInstitucion = codigo });
        r.EnsureSuccessStatusCode();
        var token = (await r.Content.ReadFromJsonAsync<LoginResp>())!.Token!;
        return new JsonWebTokenHandler().ReadJsonWebToken(token);
    }

    [Fact]
    public async Task Login_con_bandera_incluye_el_claim_debe_cambiar_clave()
    {
        var jwt = await Login("cc-claim-a", "con@cc.test", true);

        Assert.True(jwt.TryGetPayloadValue<bool>("debe_cambiar_clave", out var v));
        Assert.True(v);
    }

    [Fact]
    public async Task Login_sin_bandera_no_incluye_el_claim()
    {
        var jwt = await Login("cc-claim-b", "sin@cc.test", false);

        Assert.False(jwt.TryGetPayloadValue<bool>("debe_cambiar_clave", out _));
    }
}
