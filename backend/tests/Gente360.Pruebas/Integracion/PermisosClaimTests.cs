using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Gente360.Pruebas.Integracion;

/// <summary>El JWT lleva los permisos efectivos (solo para la UI) y /me/permisos devuelve lo mismo.</summary>
public class PermisosClaimTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Clave = "Clave-Segura-123";
    private record LoginResp(bool RequiereMfa, string? Reto, string? Token);

    private async Task<string[]> PermisosDelLogin(DatosTenant datos, string codigo, long usuarioId, string correo)
    {
        await using (var db = datos.Admin())
            await db.Usuarios.Where(u => u.Id == usuarioId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.ContrasenaHash, HashContrasena.Hash(Clave)));
        using var fabrica = new FabricaApiJwt(pg.CadenaApp);
        var r = await fabrica.CreateClient().PostAsJsonAsync("/auth/login",
            new { correo, contrasena = Clave, codigoInstitucion = codigo });
        r.EnsureSuccessStatusCode();
        var token = (await r.Content.ReadFromJsonAsync<LoginResp>())!.Token!;
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token);
        return jwt.TryGetPayloadValue<string[]>("permisos", out var p) ? p : [];
    }

    [Fact]
    public async Task Jwt_de_usuario_con_catalogos_editar_incluye_ese_permiso()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("jwt-perm-a");
        var u = await datos.Usuario(inst, "con@jwtperm.test", permisos: ("catalogos", "editar"));

        var permisos = await PermisosDelLogin(datos, "jwt-perm-a", u, "con@jwtperm.test");

        Assert.Contains("catalogos.editar", permisos);
        Assert.DoesNotContain("*", permisos);
    }

    [Fact]
    public async Task Jwt_de_usuario_sin_el_permiso_no_lo_incluye()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("jwt-perm-b");
        var u = await datos.Usuario(inst, "sin@jwtperm.test", permisos: ("personas", "ver"));

        var permisos = await PermisosDelLogin(datos, "jwt-perm-b", u, "sin@jwtperm.test");

        Assert.DoesNotContain("catalogos.editar", permisos);
        Assert.Contains("personas.ver", permisos);
    }

    [Fact]
    public async Task Jwt_de_admin_lleva_solo_el_marcador_asterisco()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("jwt-perm-c");
        var u = await datos.Usuario(inst, "adm@jwtperm.test", admin: true);

        var permisos = await PermisosDelLogin(datos, "jwt-perm-c", u, "adm@jwtperm.test");

        Assert.Equal(["*"], permisos);
    }

    [Fact]
    public async Task Me_permisos_devuelve_la_lista_efectiva_sin_duplicados()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("jwt-perm-d");
        var u = await datos.UsuarioPoblacion(inst, "lst@jwtperm.test", null, ("catalogos", "editar"), ("personas", "ver"));
        var c = datos.Cliente(u, inst);

        var lista = await c.GetFromJsonAsync<string[]>("/me/permisos");

        Assert.Equal(["catalogos.editar", "personas.ver"], lista!.OrderBy(x => x).ToArray());
    }

    [Fact]
    public async Task Me_permisos_de_admin_devuelve_asterisco_y_exige_autenticacion()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("jwt-perm-e");
        var u = await datos.Usuario(inst, "adm@jwtperm-e.test", admin: true);

        var lista = await datos.Cliente(u, inst).GetFromJsonAsync<string[]>("/me/permisos");
        Assert.Equal(["*"], lista!);

        var anonimo = new FabricaApi(pg.CadenaApp).CreateClient();
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/me/permisos")).StatusCode);
    }
}
