using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Gente360.Pruebas.Integracion;

/// <summary>API con JWT REAL (sin el esquema de prueba) y secreto de firma en memoria.</summary>
public sealed class FabricaApiJwt(string cadenaApp) : WebApplicationFactory<Program>
{
    public const string Secreto = "secreto-de-pruebas-solo-para-tests-0123456789";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Gente360"] = cadenaApp,
                ["Jwt:Secreto"] = Secreto,
            }));
    }
}

public class AutenticacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Clave = "Clave-Segura-123";
    private const string CodigoInst = "ifam-auth";
    private long _institucionId;
    private FabricaApiJwt _fabrica = null!;

    private Gente360DbContext Admin() =>
        new(new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(pg.CadenaAdmin).Options);

    public async Task InitializeAsync()
    {
        // Siembra con el contexto ADMIN (superusuario, sin RLS): aun no hay alta de usuarios en el Incremento 1.
        await using var db = Admin();

        var inst = await db.Instituciones.FirstOrDefaultAsync(i => i.Codigo == CodigoInst);
        if (inst is null)
        {
            inst = new Institucion { Codigo = CodigoInst, Nombre = "IFAM auth", Tipo = TipoInstitucion.Publico, PaqueteNormativo = "x" };
            db.Instituciones.Add(inst);
            await db.SaveChangesAsync();

            var rolPlataforma = new Rol { InstitucionId = null, Nombre = "admin_plataforma", EsAdmin = true };
            var rolInst = new Rol { InstitucionId = inst.Id, Nombre = "rrhh" };
            db.Roles.AddRange(rolPlataforma, rolInst);
            await db.SaveChangesAsync();

            var hash = HashContrasena.Hash(Clave);
            var admin = new Usuario { InstitucionId = null, Correo = "root@plataforma.test", Nombre = "Root", ContrasenaHash = hash };
            var ana = new Usuario
            {
                InstitucionId = inst.Id, Correo = "ana@ifam.test", Nombre = "Ana", ContrasenaHash = hash,
                MfaHabilitado = true, TotpSecret = TotpServicio.NuevoSecreto(),
            };
            var beto = new Usuario { InstitucionId = inst.Id, Correo = "beto@ifam.test", Nombre = "Beto", ContrasenaHash = hash };
            db.Usuarios.AddRange(admin, ana, beto);
            await db.SaveChangesAsync();
            db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = admin.Id, RolId = rolPlataforma.Id, InstitucionId = null });
            db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = ana.Id, RolId = rolInst.Id, InstitucionId = inst.Id });
            await db.SaveChangesAsync();
        }
        _institucionId = inst.Id;
        _fabrica = new FabricaApiJwt(pg.CadenaApp);
    }

    public Task DisposeAsync() { _fabrica.Dispose(); return Task.CompletedTask; }

    private record LoginResp(bool RequiereMfa, string? Reto, string? Token);
    private record TokenResp(string Token);

    private async Task<string> SecretoDeAna()
    {
        await using var db = Admin();
        return (await db.Usuarios.SingleAsync(u => u.Correo == "ana@ifam.test")).TotpSecret!;
    }

    [Fact]
    public async Task Login_correcto_con_mfa_devuelve_jwt_con_institucion()
    {
        var c = _fabrica.CreateClient();

        var login = await c.PostAsJsonAsync("/auth/login",
            new { correo = "ana@ifam.test", contrasena = Clave, codigoInstitucion = CodigoInst });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var r = await login.Content.ReadFromJsonAsync<LoginResp>();
        Assert.True(r!.RequiereMfa);
        Assert.Null(r.Token); // con MFA el login NO emite el JWT final
        Assert.False(string.IsNullOrEmpty(r.Reto));

        var codigo = TotpServicio.Generar(await SecretoDeAna());
        var mfa = await c.PostAsJsonAsync("/auth/mfa", new { reto = r.Reto, codigo });
        Assert.Equal(HttpStatusCode.OK, mfa.StatusCode);
        var token = (await mfa.Content.ReadFromJsonAsync<TokenResp>())!.Token;

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token);
        Assert.Equal(_institucionId.ToString(), jwt.Claims.Single(x => x.Type == "institucion_id").Value);
        Assert.False(string.IsNullOrEmpty(jwt.Claims.Single(x => x.Type == "sub").Value));
        Assert.Contains(jwt.Claims, x => x.Type == "role" && x.Value == "rrhh");
    }

    [Fact]
    public async Task Login_sin_mfa_de_plataforma_emite_jwt_sin_institucion_y_abre_endpoints_de_plataforma()
    {
        var c = _fabrica.CreateClient();

        var login = await c.PostAsJsonAsync("/auth/login", new { correo = "root@plataforma.test", contrasena = Clave });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var r = await login.Content.ReadFromJsonAsync<LoginResp>();
        Assert.False(r!.RequiereMfa);

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(r.Token);
        Assert.DoesNotContain(jwt.Claims, x => x.Type == "institucion_id");

        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", r.Token);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/plataforma/instituciones")).StatusCode);
    }

    [Fact]
    public async Task Jwt_de_usuario_de_institucion_no_abre_endpoints_de_plataforma_y_sin_token_es_401()
    {
        var c = _fabrica.CreateClient();
        var login = await c.PostAsJsonAsync("/auth/login",
            new { correo = "beto@ifam.test", contrasena = Clave, codigoInstitucion = CodigoInst });
        var token = (await login.Content.ReadFromJsonAsync<LoginResp>())!.Token;

        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/plataforma/instituciones")).StatusCode);
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/plataforma/instituciones")).StatusCode);
    }

    [Fact]
    public async Task Login_contrasena_incorrecta_401()
    {
        var r = await _fabrica.CreateClient().PostAsJsonAsync("/auth/login",
            new { correo = "ana@ifam.test", contrasena = "mala", codigoInstitucion = CodigoInst });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);

        // La fabrica scoped de BitacoraServicio funciona dentro de la peticion: queda el intento fallido, con su institucion.
        await using var db = Admin();
        var ana = await db.Usuarios.SingleAsync(u => u.Correo == "ana@ifam.test");
        Assert.Contains(await db.Bitacora.ToListAsync(),
            b => b.Accion == "login_fallido" && b.EntidadId == ana.Id.ToString() && b.InstitucionId == _institucionId);
    }

    [Theory]
    [InlineData("ana@ifam.test", null)]           // usuario de institucion sin codigo: no existe a nivel plataforma
    [InlineData("ana@ifam.test", "no-existe")]    // codigo desconocido
    [InlineData("nadie@ifam.test", CodigoInst)]   // usuario inexistente
    public async Task Login_con_credenciales_que_no_resuelven_da_401(string correo, string? codigo)
    {
        var r = await _fabrica.CreateClient().PostAsJsonAsync("/auth/login",
            new { correo, contrasena = Clave, codigoInstitucion = codigo });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Mfa_codigo_invalido_rechazado()
    {
        var c = _fabrica.CreateClient();
        var login = await c.PostAsJsonAsync("/auth/login",
            new { correo = "ana@ifam.test", contrasena = Clave, codigoInstitucion = CodigoInst });
        var reto = (await login.Content.ReadFromJsonAsync<LoginResp>())!.Reto;

        var r = await c.PostAsJsonAsync("/auth/mfa", new { reto, codigo = "000000" });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Mfa_con_reto_falso_o_con_jwt_de_acceso_como_reto_rechazado()
    {
        var c = _fabrica.CreateClient();
        var codigo = TotpServicio.Generar(await SecretoDeAna());

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await c.PostAsJsonAsync("/auth/mfa", new { reto = "basura", codigo })).StatusCode);

        // Un JWT de acceso (otra audiencia) no sirve como reto.
        var login = await c.PostAsJsonAsync("/auth/login",
            new { correo = "beto@ifam.test", contrasena = Clave, codigoInstitucion = CodigoInst });
        var acceso = (await login.Content.ReadFromJsonAsync<LoginResp>())!.Token;
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await c.PostAsJsonAsync("/auth/mfa", new { reto = acceso, codigo })).StatusCode);
    }

    [Fact]
    public async Task Reto_mfa_no_sirve_como_jwt_de_acceso()
    {
        var c = _fabrica.CreateClient();
        var login = await c.PostAsJsonAsync("/auth/login",
            new { correo = "ana@ifam.test", contrasena = Clave, codigoInstitucion = CodigoInst });
        var reto = (await login.Content.ReadFromJsonAsync<LoginResp>())!.Reto;

        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reto);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/plataforma/instituciones")).StatusCode);
    }
}
