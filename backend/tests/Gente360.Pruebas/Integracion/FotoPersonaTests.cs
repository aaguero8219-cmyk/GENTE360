using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Infraestructura.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class FotoPersonaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5];

    private static MultipartFormDataContent Cuerpo(byte[] contenido)
    {
        var f = new MultipartFormDataContent();
        var parte = new ByteArrayContent(contenido);
        parte.Headers.ContentType = new("image/png");
        f.Add(parte, "archivo", "foto.png");
        return f;
    }

    [Fact]
    public async Task Subir_y_obtener_foto()
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "foto-ok");
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{p}/foto")).StatusCode);

        var r = await c.PostAsync($"/personas/{p}/foto", Cuerpo(Png));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creado = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("normal", creado.GetProperty("confidencialidad").GetString());

        var g = await c.GetAsync($"/personas/{p}/foto");
        Assert.Equal(HttpStatusCode.OK, g.StatusCode);
        Assert.Equal(Png, await g.Content.ReadAsByteArrayAsync());

        var persona = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}");
        Assert.Equal($"/personas/{p}/foto", persona.GetProperty("fotoUrl").GetString());
        var resumen = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/expediente");
        Assert.Equal($"/personas/{p}/foto", resumen.GetProperty("persona").GetProperty("fotoUrl").GetString());
    }

    [Fact]
    public async Task Tipo_foto_se_asegura_una_sola_vez()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("foto-tipo");
        await using var db = datos.Admin();
        var a = await TiposDocumentalesPersona.AsegurarAsync(db, inst);
        var b = await TiposDocumentalesPersona.AsegurarAsync(db, inst);
        Assert.Equal(a, b);
        Assert.Equal(1, await db.TiposDocumentales.CountAsync(t => t.InstitucionId == inst && t.Codigo == "foto-persona"));
    }

    [Fact]
    public async Task Foto_es_normal_y_visible_para_el_dueno()
    {
        var (datos, inst, rh, p) = await NombramientosTests.Entorno(pg, "foto-dueno");
        Assert.Equal(HttpStatusCode.Created, (await rh.PostAsync($"/personas/{p}/foto", Cuerpo(Png))).StatusCode);
        var dueno = datos.Cliente(await datos.UsuarioPoblacion(inst, "d@foto-dueno.test", p), inst);
        var g = await dueno.GetAsync("/me/foto");
        Assert.Equal(HttpStatusCode.OK, g.StatusCode);
        Assert.Equal(Png, await g.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Fuera_de_alcance_responde_404_en_post_y_get()
    {
        var (datos, inst, rh, p) = await NombramientosTests.Entorno(pg, "foto-alc");
        Assert.Equal(HttpStatusCode.Created, (await rh.PostAsync($"/personas/{p}/foto", Cuerpo(Png))).StatusCode);
        long unidad;
        await using (var db = datos.Admin())
        {
            var u = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = "U-ALC", Nombre = "U-ALC" };
            db.Unidades.Add(u);
            await db.SaveChangesAsync();
            unidad = u.Id;
            (await db.Personas.FindAsync(p))!.UnidadId = unidad;
            await db.SaveChangesAsync();
        }
        var limitado = datos.Cliente(await datos.UsuarioPoblacion(inst, "l@foto-alc.test", null, ("personas", "ver"), ("personas", "editar")), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await limitado.PostAsync($"/personas/{p}/foto", Cuerpo(Png))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await limitado.GetAsync($"/personas/{p}/foto")).StatusCode);
    }

    [Fact]
    public async Task Foto_confidencial_por_ruta_generica_no_se_sirve()
    {
        var (datos, inst, rh, p) = await NombramientosTests.Entorno(pg, "foto-conf");
        long tipo;
        await using (var db = datos.Admin())
        {
            tipo = await TiposDocumentalesPersona.AsegurarAsync(db, inst);
            db.Documentos.Add(new Gente360.Dominio.Documentos.Documento
            {
                InstitucionId = inst, PersonaId = p, TipoDocumentalId = tipo, Nombre = "secreta.png", HuellaSha256 = new string('a', 64),
                ReferenciaObjeto = "x", TamanoBytes = 1, Confidencialidad = Gente360.Dominio.Documentos.NivelConfidencialidad.Confidencial,
                Fecha = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound, (await rh.GetAsync($"/personas/{p}/foto")).StatusCode);
        var persona = await rh.GetFromJsonAsync<JsonElement>($"/personas/{p}");
        Assert.Equal(JsonValueKind.Null, persona.GetProperty("fotoUrl").ValueKind);
    }
}
