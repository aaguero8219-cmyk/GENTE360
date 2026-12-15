using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gente360.Pruebas.Integracion;

public class PersonaDtosDatosNuevosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static object Alta(string numero, string? sexo = "femenino") => new
    {
        tipoIdentificacion = "Cedula", numeroIdentificacion = numero, nombre = "Rosa", primerApellido = "Vega",
        estadoCivil = "casado", nacionalidad = "Costarricense", sexo,
    };

    [Fact]
    public async Task Get_persona_devuelve_campos_nuevos()
    {
        var (_, _, c, _) = await NombramientosTests.Entorno(pg, "pdn-get");
        var alta = await c.PostAsJsonAsync("/personas", Alta("PDN-1"));
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var id = (await alta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var p = await c.GetFromJsonAsync<JsonElement>($"/personas/{id}");
        Assert.Equal("casado", p.GetProperty("estadoCivil").GetString());
        Assert.Equal("Costarricense", p.GetProperty("nacionalidad").GetString());
        Assert.Equal("femenino", p.GetProperty("sexo").GetString());
    }

    [Fact]
    public async Task Alta_rechaza_sexo_invalido()
    {
        var (_, _, c, _) = await NombramientosTests.Entorno(pg, "pdn-sexo");
        var r = await c.PostAsJsonAsync("/personas", Alta("PDN-2", "otro"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [Fact]
    public async Task Expediente_resumen_incluye_campos_nuevos()
    {
        var (_, _, c, _) = await NombramientosTests.Entorno(pg, "pdn-exp");
        var alta = await c.PostAsJsonAsync("/personas", Alta("PDN-3"));
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var id = (await alta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var e = await c.GetFromJsonAsync<JsonElement>($"/personas/{id}/expediente");
        var persona = e.GetProperty("persona");
        Assert.Equal("casado", persona.GetProperty("estadoCivil").GetString());
        Assert.Equal("Costarricense", persona.GetProperty("nacionalidad").GetString());
        Assert.Equal("femenino", persona.GetProperty("sexo").GetString());
    }
}
