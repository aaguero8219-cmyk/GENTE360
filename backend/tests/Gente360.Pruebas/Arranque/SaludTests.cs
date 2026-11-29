using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Gente360.Pruebas.Arranque;

/// <summary>
/// Fabrica hermetica: entorno Testing (Program omite ValidateOnStart de Jwt:Secreto y exige
/// DataProtection:Ruta solo fuera de Testing) y secreto inyectado en memoria, sin user-secrets.
/// /salud no toca la base de datos, por eso no requiere Postgres.
/// </summary>
public sealed class FabricaSalud : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secreto"] = "secreto-de-pruebas-solo-para-tests-0123456789",
            }));
    }
}

public class SaludTests : IClassFixture<FabricaSalud>
{
    private readonly FabricaSalud _fabrica;

    public SaludTests(FabricaSalud fabrica) => _fabrica = fabrica;

    [Fact]
    public async Task Salud_responde_ok()
    {
        var cliente = _fabrica.CreateClient();

        var respuesta = await cliente.GetAsync("/salud");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.Equal("ok", cuerpo!["estado"]);
    }
}
