using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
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
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Gente360"] = cadenaApp }));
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
