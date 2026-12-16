using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Catalogos;

namespace Gente360.Pruebas.Integracion;

/// <summary>La lista y la descarga genericas respetan la confidencialidad: solo discapacidad.ver libera lo no-normal.</summary>
public class DocumentosConfidencialidadTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private async Task<(HttpClient Sin, HttpClient Con, long Persona, long DocNormal, long DocConf)> Escenario(string codigo)
    {
        var (d, inst, rh, p) = await NombramientosTests.Entorno(pg, codigo);
        long tipo;
        await using (var db = d.Admin())
        {
            var t = new TipoDocumental { InstitucionId = inst, Codigo = "T", Nombre = "Tipo" };
            db.TiposDocumentales.Add(t);
            await db.SaveChangesAsync();
            tipo = t.Id;
        }
        var normal = await Subir(rh, p, tipo, "normal", "Normal.pdf");
        var conf = await Subir(rh, p, tipo, "confidencial", "Dictamen.pdf");
        var sin = d.Cliente(await d.Usuario(inst, $"s@{codigo}.test", false, ("personas", "ver")), inst);
        var con = d.Cliente(await d.Usuario(inst, $"c@{codigo}.test", false, ("personas", "ver"), ("discapacidad", "ver")), inst);
        return (sin, con, p, normal, conf);
    }

    private static async Task<long> Subir(HttpClient rh, long persona, long tipo, string confidencialidad, string nombre)
    {
        var f = new MultipartFormDataContent();
        var parte = new ByteArrayContent(Encoding.UTF8.GetBytes("%PDF-1.4 " + nombre + " " + Guid.NewGuid()));
        parte.Headers.ContentType = new("application/pdf");
        f.Add(parte, "archivo", "archivo.pdf");
        f.Add(new StringContent(tipo.ToString()), "tipoDocumentalId");
        f.Add(new StringContent(confidencialidad), "confidencialidad");
        f.Add(new StringContent(nombre), "nombre");
        var r = await rh.PostAsync($"/personas/{persona}/documentos", f);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task<long[]> Ids(HttpClient c, long persona)
    {
        var r = await c.GetAsync($"/personas/{persona}/documentos");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Select(e => e.GetProperty("id").GetInt64()).ToArray();
    }

    [Fact]
    public async Task Confidencial_oculto_sin_clearance()
    {
        var (sin, _, p, normal, conf) = await Escenario("dc-oculto");
        var ids = await Ids(sin, p);
        Assert.DoesNotContain(conf, ids);
        Assert.Contains(normal, ids);
        Assert.Equal(HttpStatusCode.NotFound, (await sin.GetAsync($"/personas/{p}/documentos/{conf}")).StatusCode);
    }

    [Fact]
    public async Task Confidencial_visible_con_clearance()
    {
        var (_, con, p, _, conf) = await Escenario("dc-visible");
        Assert.Contains(conf, await Ids(con, p));
        Assert.Equal(HttpStatusCode.OK, (await con.GetAsync($"/personas/{p}/documentos/{conf}")).StatusCode);
    }

    [Fact]
    public async Task Normal_siempre_visible()
    {
        var (sin, con, p, normal, _) = await Escenario("dc-normal");
        foreach (var c in new[] { sin, con })
        {
            Assert.Contains(normal, await Ids(c, p));
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/personas/{p}/documentos/{normal}")).StatusCode);
        }
    }
}
