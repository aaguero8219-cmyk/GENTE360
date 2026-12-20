using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Catalogos;

namespace Gente360.Pruebas.Integracion;

public class DocumentoEntidadTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private async Task<long> TipoDoc(long inst, string codigo)
    {
        await using var db = new DatosTenant(pg).Admin();
        var t = new TipoDocumental { InstitucionId = inst, Codigo = codigo, Nombre = "Tipo " + codigo };
        db.TiposDocumentales.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static MultipartFormDataContent Cuerpo(long tipo, string? entidadTipo, string? entidadId)
    {
        var f = new MultipartFormDataContent();
        var parte = new ByteArrayContent(Encoding.UTF8.GetBytes("%PDF-1.4 respaldo " + Guid.NewGuid()));
        parte.Headers.ContentType = new("application/pdf");
        f.Add(parte, "archivo", "respaldo.pdf");
        f.Add(new StringContent(tipo.ToString()), "tipoDocumentalId");
        if (entidadTipo is not null) f.Add(new StringContent(entidadTipo), "entidadTipo");
        if (entidadId is not null) f.Add(new StringContent(entidadId), "entidadId");
        return f;
    }

    [Fact]
    public async Task Documento_amarrado_a_una_fila_se_filtra_por_entidad()
    {
        var (_, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-ent");
        var tipo = await TipoDoc(inst, "RESP");
        var r = await c.PostAsync($"/personas/{p}/documentos", Cuerpo(tipo, "capacitaciones", "77"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creado = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("capacitaciones", creado.GetProperty("entidadTipo").GetString());
        Assert.Equal(77, creado.GetProperty("entidadId").GetInt64());

        var si = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/documentos?entidadTipo=capacitaciones&entidadId=77");
        Assert.Single(si.EnumerateArray());
        var no = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/documentos?entidadTipo=capacitaciones&entidadId=78");
        Assert.Empty(no.EnumerateArray());
        var todos = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/documentos");
        Assert.Single(todos.EnumerateArray());
    }

    [Fact]
    public async Task Amarre_incompleto_es_400()
    {
        var (_, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-ent-par");
        var tipo = await TipoDoc(inst, "RESP");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo(tipo, "capacitaciones", null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo(tipo, null, "5"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo(tipo, "capacitaciones", "abc"))).StatusCode);
    }

    [Fact]
    public async Task Otra_institucion_no_ve_el_documento_amarrado()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "doc-ent-a");
        var tipo = await TipoDoc(inst, "RESP");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsync($"/personas/{p}/documentos", Cuerpo(tipo, "capacitaciones", "9"))).StatusCode);

        var instB = await datos.Institucion("doc-ent-b");
        var otro = datos.Cliente(await datos.Usuario(instB, "rh@doc-ent-b.test", false, ("personas", "ver")), instB);
        var r = await otro.GetAsync($"/personas/{p}/documentos?entidadTipo=capacitaciones&entidadId=9");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }
}
