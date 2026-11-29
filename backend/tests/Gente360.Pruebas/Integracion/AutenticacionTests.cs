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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Gente360.Pruebas.Integracion;

/// <summary>API con JWT REAL (sin el esquema de prueba) y secreto de firma en memoria.</summary>
public sealed class FabricaApiJwt(string cadenaApp, int? limitePorMinuto = null, int? mfaPorMinuto = null) : WebApplicationFactory<Program>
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
                ["Auth:RateLimit:PorMinuto"] = (limitePorMinuto ?? 60).ToString(),
                ["Auth:RateLimit:MfaPorMinuto"] = (mfaPorMinuto ?? 1000).ToString(),
            }));
    }
}

public class AutenticacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Clave = "Clave-Segura-123";
    private const string CodigoInst = "ifam-auth";
    private long _institucionId;
    private FabricaApiJwt _fabrica = null!;
    private IProtectorSecretos _protector = null!;

    private Gente360DbContext Admin() =>
        new(new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(pg.CadenaAdmin).Options);

    public async Task InitializeAsync()
    {
        // El protector sale de la API bajo prueba: siembra y verificacion comparten el mismo key ring.
        _fabrica = new FabricaApiJwt(pg.CadenaApp);
        _protector = _fabrica.Services.GetRequiredService<IProtectorSecretos>();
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
                MfaHabilitado = true, TotpSecret = _protector.Cifrar(TotpServicio.NuevoSecreto()),
            };
            var beto = new Usuario { InstitucionId = inst.Id, Correo = "beto@ifam.test", Nombre = "Beto", ContrasenaHash = hash };
            db.Usuarios.AddRange(admin, ana, beto);
            await db.SaveChangesAsync();
            db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = admin.Id, RolId = rolPlataforma.Id, InstitucionId = null });
            db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = ana.Id, RolId = rolInst.Id, InstitucionId = inst.Id });
            await db.SaveChangesAsync();
        }
        _institucionId = inst.Id;
    }

    public Task DisposeAsync() { _fabrica.Dispose(); return Task.CompletedTask; }

    private record LoginResp(bool RequiereMfa, string? Reto, string? Token);
    private record TokenResp(string Token);

    /// <summary>Usuario MFA propio por prueba: el anti-replay impide reutilizar un codigo entre pruebas.</summary>
    private async Task<(string Correo, string Secreto)> NuevoUsuarioMfa()
    {
        await using var db = Admin();
        var correo = $"mfa-{Guid.NewGuid():N}@ifam.test";
        var secreto = TotpServicio.NuevoSecreto();
        var u = new Usuario
        {
            InstitucionId = _institucionId, Correo = correo, Nombre = "Mfa", ContrasenaHash = HashContrasena.Hash(Clave),
            MfaHabilitado = true, TotpSecret = _protector.Cifrar(secreto),
        };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        var rol = await db.Roles.SingleAsync(r => r.InstitucionId == _institucionId && r.Nombre == "rrhh");
        db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = rol.Id, InstitucionId = _institucionId });
        await db.SaveChangesAsync();
        return (correo, secreto);
    }

    private async Task<string> SecretoDeAna()
    {
        await using var db = Admin();
        return _protector.Descifrar((await db.Usuarios.SingleAsync(u => u.Correo == "ana@ifam.test")).TotpSecret)!;
    }

    [Fact]
    public async Task Totp_secret_se_guarda_cifrado_y_el_login_mfa_funciona_con_el_codigo_del_secreto_original()
    {
        var c = _fabrica.CreateClient();
        var (correo, secreto) = await NuevoUsuarioMfa();

        await using (var db = Admin())
        {
            var guardado = (await db.Usuarios.SingleAsync(u => u.Correo == correo)).TotpSecret;
            Assert.False(string.IsNullOrEmpty(guardado));
            Assert.NotEqual(secreto, guardado);
            Assert.DoesNotContain(secreto, guardado!);
            Assert.Equal(secreto, _protector.Descifrar(guardado));
        }

        var login = await c.PostAsJsonAsync("/auth/login", new { correo, contrasena = Clave, codigoInstitucion = CodigoInst });
        var r = await login.Content.ReadFromJsonAsync<LoginResp>();
        var mfa = await c.PostAsJsonAsync("/auth/mfa", new { reto = r!.Reto, codigo = TotpServicio.Generar(secreto) });
        Assert.Equal(HttpStatusCode.OK, mfa.StatusCode);
    }

    [Fact]
    public async Task Totp_secret_legado_en_claro_no_verifica_y_no_rompe_el_login()
    {
        var c = _fabrica.CreateClient();
        var (correo, secreto) = await NuevoUsuarioMfa();
        await using (var db = Admin())
            await db.Usuarios.Where(u => u.Correo == correo).ExecuteUpdateAsync(s => s.SetProperty(u => u.TotpSecret, secreto));

        var login = await c.PostAsJsonAsync("/auth/login", new { correo, contrasena = Clave, codigoInstitucion = CodigoInst });
        var r = await login.Content.ReadFromJsonAsync<LoginResp>();
        var mfa = await c.PostAsJsonAsync("/auth/mfa", new { reto = r!.Reto, codigo = TotpServicio.Generar(secreto) });
        Assert.Equal(HttpStatusCode.Unauthorized, mfa.StatusCode);
    }

    [Fact]
    public async Task Login_correcto_con_mfa_devuelve_jwt_con_institucion()
    {
        var c = _fabrica.CreateClient();
        var (correo, secreto) = await NuevoUsuarioMfa();

        var login = await c.PostAsJsonAsync("/auth/login",
            new { correo, contrasena = Clave, codigoInstitucion = CodigoInst });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var r = await login.Content.ReadFromJsonAsync<LoginResp>();
        Assert.True(r!.RequiereMfa);
        Assert.Null(r.Token); // con MFA el login NO emite el JWT final
        Assert.False(string.IsNullOrEmpty(r.Reto));

        var codigo = TotpServicio.Generar(secreto);
        var mfa = await c.PostAsJsonAsync("/auth/mfa", new { reto = r.Reto, codigo });
        Assert.Equal(HttpStatusCode.OK, mfa.StatusCode);
        var token = (await mfa.Content.ReadFromJsonAsync<TokenResp>())!.Token;

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token);
        Assert.Equal(_institucionId.ToString(), jwt.Claims.Single(x => x.Type == "institucion_id").Value);
        Assert.False(string.IsNullOrEmpty(jwt.Claims.Single(x => x.Type == "sub").Value));
        Assert.Contains(jwt.Claims, x => x.Type == "role" && x.Value == "rrhh");
    }

    private record InstCreada(long Id, string? Codigo, string Nombre);

    [Fact]
    public async Task Usuario_de_institucion_creada_por_api_puede_autenticarse_con_su_codigo()
    {
        var c = _fabrica.CreateClient();
        var admin = await (await c.PostAsJsonAsync("/auth/login", new { correo = "root@plataforma.test", contrasena = Clave }))
            .Content.ReadFromJsonAsync<LoginResp>();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin!.Token);

        var alta = await c.PostAsJsonAsync("/plataforma/instituciones",
            new { nombre = "Municipalidad de Aserr\u00ed " + Guid.NewGuid().ToString("N")[..6], tipo = "Publico", paqueteNormativo = "cr-sector-publico" });
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var inst = (await alta.Content.ReadFromJsonAsync<InstCreada>())!;
        Assert.False(string.IsNullOrWhiteSpace(inst.Codigo));

        var correo = $"nuevo-{Guid.NewGuid():N}@aserri.test";
        await using (var db = Admin())
        {
            db.Usuarios.Add(new Usuario { InstitucionId = inst.Id, Correo = correo, Nombre = "Nuevo", ContrasenaHash = HashContrasena.Hash(Clave) });
            await db.SaveChangesAsync();
        }

        var anonimo = _fabrica.CreateClient();
        var login = await anonimo.PostAsJsonAsync("/auth/login", new { correo, contrasena = Clave, codigoInstitucion = inst.Codigo });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var r = await login.Content.ReadFromJsonAsync<LoginResp>();
        Assert.False(r!.RequiereMfa);
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(r.Token);
        Assert.Equal(inst.Id.ToString(), jwt.Claims.Single(x => x.Type == "institucion_id").Value);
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

    [Fact]
    public async Task Mfa_el_mismo_codigo_valido_no_sirve_dos_veces()
    {
        var c = _fabrica.CreateClient();
        var (correo, secreto) = await NuevoUsuarioMfa();
        var codigo = TotpServicio.Generar(secreto);

        async Task<HttpResponseMessage> Intento()
        {
            var login = await c.PostAsJsonAsync("/auth/login", new { correo, contrasena = Clave, codigoInstitucion = CodigoInst });
            var reto = (await login.Content.ReadFromJsonAsync<LoginResp>())!.Reto;
            return await c.PostAsJsonAsync("/auth/mfa", new { reto, codigo });
        }

        Assert.Equal(HttpStatusCode.OK, (await Intento()).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Intento()).StatusCode); // replay
    }

    [Fact]
    public async Task Login_normaliza_el_correo_a_minusculas()
    {
        var r = await _fabrica.CreateClient().PostAsJsonAsync("/auth/login",
            new { correo = "  BETO@Ifam.Test ", contrasena = Clave, codigoInstitucion = CodigoInst });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Login_fallido_registra_en_bitacora_el_correo_intentado_y_la_ip()
    {
        var correo = $"intruso-{Guid.NewGuid():N}@ifam.test";
        var r = await _fabrica.CreateClient().PostAsJsonAsync("/auth/login",
            new { correo, contrasena = "x", codigoInstitucion = CodigoInst });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);

        await using var db = Admin();
        var fila = (await db.Bitacora.ToListAsync()).Single(b => b.Accion == "login_fallido" && b.ValorAnterior!.Contains(correo));
        Assert.Contains("\"ip\"", fila.ValorAnterior);
    }

    [Fact]
    public async Task Auth_limita_la_fuerza_bruta_con_429()
    {
        using var limitada = new FabricaApiJwt(pg.CadenaApp, limitePorMinuto: 3);
        var c = limitada.CreateClient();

        var estados = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++)
            estados.Add((await c.PostAsJsonAsync("/auth/login",
                new { correo = "ana@ifam.test", contrasena = "mala", codigoInstitucion = CodigoInst })).StatusCode);

        Assert.Equal(3, estados.Count(e => e == HttpStatusCode.Unauthorized));
        Assert.Equal(3, estados.Count(e => e == HttpStatusCode.TooManyRequests));
    }
}
