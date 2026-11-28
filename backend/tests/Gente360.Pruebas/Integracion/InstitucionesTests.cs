using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Gente360.Dominio.Instituciones;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gente360.Pruebas.Integracion;

/// <summary>Esquema de autenticacion de prueba: el usuario llega en cabeceras (el JWT real se cablea en T5).</summary>
public sealed class EsquemaPrueba(
    IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
{
    public const string Nombre = "Prueba";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Usuario", out var sub))
            return Task.FromResult(AuthenticateResult.NoResult());

        var claims = new List<Claim> { new("sub", sub.ToString()) };
        if (Request.Headers.TryGetValue("X-Institucion", out var inst))
            claims.Add(new Claim("institucion_id", inst.ToString()));
        if (Request.Headers.TryGetValue("X-Roles", out var roles))
            foreach (var r in roles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries))
                claims.Add(new Claim(ClaimTypes.Role, r));

        var identidad = new ClaimsIdentity(claims, Nombre);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identidad), Nombre)));
    }
}

public sealed class FabricaApi(string cadenaApp) : WebApplicationFactory<Program>
{
    /// <summary>Carpeta temporal del almacen de objetos de las pruebas (fuera del repo).</summary>
    public static readonly string RutaAlmacen = Path.Combine(Path.GetTempPath(), "gente360-pruebas-almacen-" + Guid.NewGuid().ToString("N"));

    static FabricaApi() =>
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(RutaAlmacen, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Gente360"] = cadenaApp, ["Almacen:Ruta"] = RutaAlmacen }));
        builder.ConfigureTestServices(s =>
            s.AddAuthentication(EsquemaPrueba.Nombre)
                .AddScheme<AuthenticationSchemeOptions, EsquemaPrueba>(EsquemaPrueba.Nombre, _ => { }));
    }
}

public class InstitucionesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private HttpClient Cliente(string? usuario, string? institucion = null, string roles = "")
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        if (usuario is not null) c.DefaultRequestHeaders.Add("X-Usuario", usuario);
        if (institucion is not null) c.DefaultRequestHeaders.Add("X-Institucion", institucion);
        if (roles != "") c.DefaultRequestHeaders.Add("X-Roles", roles);
        return c;
    }

    private record Alta(string Nombre, string Tipo, string PaqueteNormativo);
    private record Item(long Id, string Nombre, string Tipo, string PaqueteNormativo);

    [Fact]
    public async Task Admin_plataforma_crea_y_lista_instituciones()
    {
        var admin = Cliente("admin", roles: "admin_plataforma");

        var creada = await admin.PostAsJsonAsync("/plataforma/instituciones",
            new Alta("IFAM demo", "Publico", "cr-sector-publico"));
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);

        var lista = await admin.GetFromJsonAsync<List<Item>>("/plataforma/instituciones");
        Assert.Contains(lista!, i => i.Nombre == "IFAM demo" && i.Tipo == "Publico" && i.Id > 0);
    }

    private record AltaConCodigo(string Nombre, string Tipo, string PaqueteNormativo, string? Codigo);
    private record Creada(long Id, string? Codigo, string Nombre);

    [Fact]
    public async Task Alta_sin_codigo_genera_slug_unico_con_sufijo_y_lo_expone_en_alta_y_listado()
    {
        var admin = Cliente("admin", roles: "admin_plataforma");
        var nombre = "Municipalidad de Aserr\u00ed Gen" + Guid.NewGuid().ToString("N")[..6];

        var a = await (await admin.PostAsJsonAsync("/plataforma/instituciones", new Alta(nombre, "Publico", "x"))).Content.ReadFromJsonAsync<Creada>();
        var b = await (await admin.PostAsJsonAsync("/plataforma/instituciones", new Alta(nombre, "Publico", "x"))).Content.ReadFromJsonAsync<Creada>();

        Assert.Matches("^[a-z0-9-]{2,40}$", a!.Codigo!);
        Assert.StartsWith("municipalidad-de-aserri-gen", a.Codigo);
        Assert.NotEqual(a.Codigo, b!.Codigo);
        Assert.EndsWith("-2", b.Codigo);
        var lista = await admin.GetFromJsonAsync<List<Creada>>("/plataforma/instituciones");
        Assert.Contains(lista!, i => i.Id == a.Id && i.Codigo == a.Codigo);
    }

    [Fact]
    public async Task Alta_con_codigo_lo_normaliza_y_un_duplicado_da_409()
    {
        var admin = Cliente("admin", roles: "admin_plataforma");
        var codigo = "dup-" + Guid.NewGuid().ToString("N")[..8];

        var ok = await admin.PostAsJsonAsync("/plataforma/instituciones", new AltaConCodigo("A", "Publico", "x", "  " + codigo.ToUpperInvariant() + " "));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(codigo, (await ok.Content.ReadFromJsonAsync<Creada>())!.Codigo);

        var dup = await admin.PostAsJsonAsync("/plataforma/instituciones", new AltaConCodigo("B", "Publico", "x", codigo));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("con espacios")]
    [InlineData("under_score")]
    public async Task Alta_con_codigo_de_formato_invalido_da_400(string codigo)
    {
        var admin = Cliente("admin", roles: "admin_plataforma");
        var r = await admin.PostAsJsonAsync("/plataforma/instituciones", new AltaConCodigo("C", "Publico", "x", codigo));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Institucion_no_admin_plataforma_recibe_403()
    {
        var usuarioInstitucion = Cliente("ana", institucion: "1", roles: "admin_plataforma");

        var respuesta = await usuarioInstitucion.GetAsync("/plataforma/instituciones");

        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
    }

    [Fact]
    public async Task Sin_autenticar_recibe_401()
    {
        var anonimo = Cliente(null);

        var respuesta = await anonimo.GetAsync("/plataforma/instituciones");

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }
}

public sealed class FabricaApiConEndpointTenant(string cadenaApp) : WebApplicationFactory<Program>
{
    /// <summary>Endpoint SOLO de prueba: devuelve lo que ve IContextoInstitucion tras el middleware.</summary>
    private sealed class FiltroEndpointTenant : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> siguiente) => app =>
        {
            siguiente(app);
            app.Map("/_test/tenant", b => b.Run(async http =>
            {
                var ctx = http.RequestServices.GetRequiredService<IContextoInstitucion>();
                await http.Response.WriteAsync(ctx.InstitucionId?.ToString() ?? "null");
            }));
        };
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Gente360"] = cadenaApp }));
        builder.ConfigureTestServices(s =>
        {
            s.AddAuthentication(EsquemaPrueba.Nombre)
                .AddScheme<AuthenticationSchemeOptions, EsquemaPrueba>(EsquemaPrueba.Nombre, _ => { });
            s.AddTransient<IStartupFilter, FiltroEndpointTenant>();
        });
    }
}

public class ResolucionTenantTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<(HttpStatusCode, string)> Llamar(HttpClient c, string? institucion)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/_test/tenant");
        req.Headers.Add("X-Usuario", "u");
        if (institucion is not null) req.Headers.Add("X-Institucion", institucion);
        var r = await c.SendAsync(req);
        return (r.StatusCode, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Middleware_expone_la_institucion_por_peticion_sin_filtrarla_entre_peticiones()
    {
        using var fabrica = new FabricaApiConEndpointTenant(pg.CadenaApp);
        using var c = fabrica.CreateClient();

        Assert.Equal((HttpStatusCode.OK, "1"), await Llamar(c, "1"));
        Assert.Equal((HttpStatusCode.OK, "2"), await Llamar(c, "2"));
        Assert.Equal((HttpStatusCode.OK, "null"), await Llamar(c, null));
        Assert.Equal((HttpStatusCode.OK, "1"), await Llamar(c, "1"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task Claim_institucion_invalido_da_403(string valor)
    {
        using var fabrica = new FabricaApiConEndpointTenant(pg.CadenaApp);
        using var c = fabrica.CreateClient();

        var (estado, _) = await Llamar(c, valor);

        Assert.Equal(HttpStatusCode.Forbidden, estado);
    }
}

public class InstitucionesValidacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private HttpClient Admin()
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", "admin");
        c.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        return c;
    }

    [Fact]
    public async Task Nombre_demasiado_largo_da_400()
    {
        var r = await Admin().PostAsJsonAsync("/plataforma/instituciones",
            new { nombre = new string('a', 201), tipo = "Publico", paqueteNormativo = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Paquete_normativo_demasiado_largo_da_400()
    {
        var r = await Admin().PostAsJsonAsync("/plataforma/instituciones",
            new { nombre = "n", tipo = "Publico", paqueteNormativo = new string('p', 101) });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Tipo_entero_da_400()
    {
        var r = await Admin().PostAsJsonAsync("/plataforma/instituciones",
            new { nombre = "n", tipo = 99, paqueteNormativo = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Tipo_ausente_da_400()
    {
        var r = await Admin().PostAsJsonAsync("/plataforma/instituciones",
            new { nombre = "n", paqueteNormativo = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
