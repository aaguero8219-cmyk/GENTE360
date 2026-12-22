using System.Net;
using System.Text.Json;

namespace Gente360.Pruebas.Integracion;

public class ExpedienteHistoricoEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient Rh)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await VacSiembra.Persona(d, inst, codigo, null);
        var rh = await d.UsuarioPoblacion(inst, "rh@" + codigo + ".test", null, ("expediente", "ver"), ("personas", "ver.todas"));
        return (d, inst, persona, d.Cliente(rh, inst));
    }

    [Fact]
    public async Task Xlsx_en_alcance_devuelve_archivo_zip()
    {
        var (_, _, p, c) = await Entorno("eh-xls");
        var r = await c.GetAsync($"/personas/{p}/expediente/historico.xlsx");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(Xlsx, r.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", r.Content.Headers.ContentDisposition!.DispositionType);
        Assert.EndsWith(".xlsx", r.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var b = await r.Content.ReadAsByteArrayAsync();
        Assert.True(b.Length > 4 && b[0] == 0x50 && b[1] == 0x4B);
    }

    [Fact]
    public async Task Pdf_en_alcance_devuelve_archivo_pdf()
    {
        var (_, _, p, c) = await Entorno("eh-pdf");
        var r = await c.GetAsync($"/personas/{p}/expediente/historico.pdf");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", r.Content.Headers.ContentDisposition!.DispositionType);
        Assert.EndsWith(".pdf", r.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var b = await r.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(b, 0, 4));
    }

    [Fact]
    public async Task Json_trae_las_cuatro_secciones()
    {
        var (_, _, p, c) = await Entorno("eh-json");
        var r = await c.GetAsync($"/personas/{p}/expediente/historico");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        var raiz = doc.RootElement;
        foreach (var k in new[] { "nombramientos", "incapacidades", "cursos", "vacaciones" })
            Assert.Equal(JsonValueKind.Array, raiz.GetProperty(k).ValueKind);
        Assert.Equal("vac-eh-json", raiz.GetProperty("identificacion").GetString());
    }

    [Fact]
    public async Task Sin_permiso_da_403_en_las_tres_rutas()
    {
        var (d, inst, p, _) = await Entorno("eh-403");
        var nada = d.Cliente(await d.UsuarioPoblacion(inst, "nada@eh-403.test", null), inst);
        foreach (var ruta in new[] { "", ".xlsx", ".pdf" })
            Assert.Equal(HttpStatusCode.Forbidden, (await nada.GetAsync($"/personas/{p}/expediente/historico{ruta}")).StatusCode);
    }

    [Fact]
    public async Task Fuera_de_alcance_da_404()
    {
        var (d, inst, p, _) = await Entorno("eh-alc");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "sin@eh-alc.test", null, ("expediente", "ver")), inst);
        foreach (var ruta in new[] { "", ".xlsx", ".pdf" })
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{p}/expediente/historico{ruta}")).StatusCode);
    }

    [Fact]
    public async Task Persona_inexistente_o_de_otra_institucion_da_404()
    {
        var (d, _, _, c) = await Entorno("eh-t1");
        var inst2 = await d.Institucion("eh-t2");
        var ajena = await VacSiembra.Persona(d, inst2, "eh-t2", null);
        foreach (var id in new[] { ajena, 987654321L })
            foreach (var ruta in new[] { "", ".xlsx", ".pdf" })
                Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{id}/expediente/historico{ruta}")).StatusCode);
    }
}
