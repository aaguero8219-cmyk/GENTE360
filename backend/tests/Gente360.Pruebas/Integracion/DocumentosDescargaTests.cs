using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Catalogos;

namespace Gente360.Pruebas.Integracion;

public class DocumentosDescargaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Doc(long Id, byte[] Bytes);

    /// <summary>RH (con alcance total) crea una persona y le sube un documento real por el POST existente.</summary>
    private async Task<(DatosTenant D, long Inst, HttpClient Rh, long Persona, long Tipo)> Rh(string codigo)
    {
        var (d, inst, c, p) = await NombramientosTests.Entorno(pg, codigo);
        await using var db = d.Admin();
        var t = new TipoDocumental { InstitucionId = inst, Codigo = "T", Nombre = "Tipo" };
        db.TiposDocumentales.Add(t);
        await db.SaveChangesAsync();
        return (d, inst, c, p, t.Id);
    }

    private static async Task<Doc> Subir(HttpClient rh, long persona, long tipo, string confidencialidad, string nombre)
    {
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4 " + nombre + " " + Guid.NewGuid());
        var f = new MultipartFormDataContent();
        var parte = new ByteArrayContent(bytes);
        parte.Headers.ContentType = new("application/pdf");
        f.Add(parte, "archivo", "archivo.pdf");
        f.Add(new StringContent(tipo.ToString()), "tipoDocumentalId");
        f.Add(new StringContent(confidencialidad), "confidencialidad");
        f.Add(new StringContent(nombre), "nombre");
        var r = await rh.PostAsync($"/personas/{persona}/documentos", f);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return new Doc((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64(), bytes);
    }

    private static async Task<HttpClient> Propio(DatosTenant d, long inst, long persona, string codigo) =>
        d.Cliente(await d.UsuarioPoblacion(inst, $"yo@{codigo}.test", persona), inst);

    [Fact]
    public async Task Self_descarga_su_documento_normal_con_nombre_y_bytes()
    {
        var (d, inst, rh, p, tipo) = await Rh("dd-self");
        var doc = await Subir(rh, p, tipo, "normal", "Titulo.pdf");
        var yo = await Propio(d, inst, p, "dd-self");

        var r = await yo.GetAsync($"/me/documentos/{doc.Id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("attachment", r.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("Titulo.pdf", r.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        Assert.Equal(doc.Bytes, await r.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("confidencial")]
    [InlineData("reservado")]
    public async Task Self_no_descarga_documento_propio_no_normal(string nivel)
    {
        var (d, inst, rh, p, tipo) = await Rh("dd-nn-" + nivel);
        var doc = await Subir(rh, p, tipo, nivel, "Secreto.pdf");
        var yo = await Propio(d, inst, p, "dd-nn-" + nivel);
        Assert.Equal(HttpStatusCode.NotFound, (await yo.GetAsync($"/me/documentos/{doc.Id}")).StatusCode);
    }

    [Fact]
    public async Task Self_no_descarga_documento_de_otra_persona()
    {
        var (d, inst, rh, p, tipo) = await Rh("dd-otra");
        var r = await rh.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = "2-dd-otra", nombre = "Luis", primerApellido = "Rojas", fechaIngreso = "2020-01-01",
        });
        var otra = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var docAjeno = await Subir(rh, otra, tipo, "normal", "Ajeno.pdf");
        var yo = await Propio(d, inst, p, "dd-otra");
        Assert.Equal(HttpStatusCode.NotFound, (await yo.GetAsync($"/me/documentos/{docAjeno.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await yo.GetAsync("/me/documentos/999999")).StatusCode);
    }

    [Fact]
    public async Task Usuario_sin_persona_recibe_409()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dd-nolig");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@dd-nolig.test", null), inst);
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync("/me/documentos/1")).StatusCode);
    }

    [Fact]
    public async Task Rh_descarga_cualquier_nivel_con_permiso_y_poblacion()
    {
        var (d, inst, rhSube, p, tipo) = await Rh("dd-rh");
        var doc = await Subir(rhSube, p, tipo, "reservado", "Reservado.pdf");
        // Lo no-normal exige la clearance discapacidad.ver (Inc 18): sin ella la descarga generica da 404.
        Assert.Equal(HttpStatusCode.NotFound, (await rhSube.GetAsync($"/personas/{p}/documentos/{doc.Id}")).StatusCode);
        var rh = d.Cliente(await d.Usuario(inst, "c@dd-rh.test", false, ("personas", "ver"), ("discapacidad", "ver")), inst);

        var r = await rh.GetAsync($"/personas/{p}/documentos/{doc.Id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Reservado.pdf", r.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        Assert.Equal(doc.Bytes, await r.Content.ReadAsByteArrayAsync());

        // el documento no pertenece a la persona de la ruta
        Assert.Equal(HttpStatusCode.NotFound, (await rh.GetAsync($"/personas/{p}/documentos/999999")).StatusCode);
    }

    [Fact]
    public async Task Rh_sin_permiso_403_y_fuera_de_poblacion_404()
    {
        var (d, inst, rh, p, tipo) = await Rh("dd-gate");
        var doc = await Subir(rh, p, tipo, "normal", "Normal.pdf");

        var sinPermiso = d.Cliente(await d.UsuarioPoblacion(inst, "s@dd-gate.test", null), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync($"/personas/{p}/documentos/{doc.Id}")).StatusCode);

        // con personas.ver pero sin alcance total ni unidad: la persona queda fuera de su poblacion
        var limitado = d.Cliente(await d.UsuarioPoblacion(inst, "l@dd-gate.test", null, ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await limitado.GetAsync($"/personas/{p}/documentos/{doc.Id}")).StatusCode);
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var (da, insta, rha, pa, tipoa) = await Rh("dd-isoA");
        var (_, _, rhb, pb, tipob) = await Rh("dd-isoB");
        var docB = await Subir(rhb, pb, tipob, "normal", "DeB.pdf");

        var yoA = await Propio(da, insta, pa, "dd-isoA");
        Assert.Equal(HttpStatusCode.NotFound, (await yoA.GetAsync($"/me/documentos/{docB.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rha.GetAsync($"/personas/{pb}/documentos/{docB.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rha.GetAsync($"/personas/{pa}/documentos/{docB.Id}")).StatusCode);
        _ = tipoa;
    }
}
