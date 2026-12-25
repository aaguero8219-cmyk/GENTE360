using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class GradoAcademicoTipoCategoriaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private HttpClient Editor = null!;
    private async Task<(HttpClient C, long P, object Base)> Preparar(string marca)
    {
        var (datos, inst0, c, p) = await NombramientosTests.Entorno(pg, marca);
        Editor = datos.Cliente(await datos.Usuario(inst0, $"edit@{marca}.test", permisos: [("expediente", "editar"), ("personas", "ver.todas")]), inst0);
        long nivel, inst;
        await using (var db = new DatosTenant(pg).Admin())
        {
            nivel = await db.NivelesAcademicos.Select(x => x.Id).FirstAsync();
            inst = await db.InstitucionesEducativas.Select(x => x.Id).FirstAsync();
        }
        return (c, p, new { nivel, inst });
    }

    private static Dictionary<string, object?> Cuerpo(dynamic b, object? tipoCategoria)
    {
        var d = new Dictionary<string, object?>
        {
            ["nivelAcademicoId"] = b.nivel, ["institucionEducativaId"] = b.inst, ["carrera"] = "Inform\u00e1tica",
            ["titulo"] = "Licenciatura", ["fechaObtencion"] = "2015-12-01", ["numeroTituloRegistro"] = "REG-1",
        };
        if (tipoCategoria is not null) d["tipoCategoria"] = tipoCategoria;
        return d;
    }

    [Fact]
    public async Task Grado_persiste_y_devuelve_tipo_de_categoria_en_alta_y_edicion()
    {
        var (c, p, b) = await Preparar("gtc-ok");
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/grados", Cuerpo(b, "Profesional"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var fila = (await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/atestados")).GetProperty("grados").EnumerateArray().Single();
        Assert.Equal("Profesional", fila.GetProperty("tipoCategoria").GetString());

        await using (var db = new DatosTenant(pg).Admin())
            await db.GradosAcademicos.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.EstadoVerificacion, Gente360.Dominio.Expediente.Atestados.EstadoVerificacion.RequiereSubsanacion));
        var put = await Editor.PutAsJsonAsync($"/personas/{p}/atestados/grados/{id}", Cuerpo(b, "NoProfesional"));
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        fila = (await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/atestados")).GetProperty("grados").EnumerateArray().Single();
        Assert.Equal("NoProfesional", fila.GetProperty("tipoCategoria").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("Otro")]
    public async Task Grado_rechaza_tipo_de_categoria_vacio_numerico_o_indefinido(string? valor)
    {
        var (c, p, b) = await Preparar("gtc-bad" + (valor ?? "nul") + valor?.Length);
        var cuerpo = Cuerpo(b, valor);
        if (valor is null) cuerpo.Remove("tipoCategoria");
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/grados", cuerpo);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
