using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Endpoints de constancias: autoservicio, RH (permiso + poblacion) y verificacion publica anonima.</summary>
public class ConstanciasApiTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record Emitida(long Id, string Numero, string Codigo, string Tipo);
    private record Meta(long Id, string Numero, string Codigo, string Tipo, string Estado);
    private record Peticion(string Tipo);
    private record Anular(string? Motivo);

    private static async Task Nombramiento(DatosTenant d, long inst, long persona)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "Analista de Sistemas", Clase = "Profesional 1",
            Jornada = "Tiempo completo", Condicion = Condicion.Propiedad,
            VigenciaDesde = new DateOnly(2018, 3, 1), VigenciaHasta = null, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient C)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await VacSiembra.Persona(d, inst, codigo, null, conPrograma: false);
        await Nombramiento(d, inst, persona);
        var u = await d.UsuarioPoblacion(inst, "yo@" + codigo + ".test", persona);
        return (d, inst, persona, d.Cliente(u, inst));
    }

    private HttpClient Anonimo() => new FabricaApi(pg.CadenaApp).CreateClient();

    [Fact]
    public async Task Autoservicio_emite_lista_y_descarga_el_pdf_propio()
    {
        var (_, _, _, c) = await Entorno("ca-me");
        var r = await c.PostAsJsonAsync("/me/constancias", new Peticion("Laboral"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var e = (await r.Content.ReadFromJsonAsync<Emitida>())!;
        Assert.StartsWith("CONST-", e.Numero);
        Assert.False(string.IsNullOrWhiteSpace(e.Codigo));

        var lista = (await c.GetFromJsonAsync<List<Meta>>("/me/constancias"))!;
        Assert.Contains(lista, x => x.Id == e.Id && x.Estado == "Vigente");

        var pdf = await c.GetAsync($"/me/constancias/{e.Id}/pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [Fact]
    public async Task Autoservicio_sin_persona_ligada_409_y_sin_nombramiento_409()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ca-nolig");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@ca-nolig.test", null), inst);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/me/constancias", new Peticion("Laboral"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync("/me/constancias")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync("/me/constancias/1/pdf")).StatusCode);

        // Ligado pero sin nombramiento vigente: 409 con el motivo.
        var persona = await VacSiembra.Persona(d, inst, "ca-nolig-p", null, conPrograma: false);
        var c2 = d.Cliente(await d.UsuarioPoblacion(inst, "y@ca-nolig.test", persona), inst);
        var r = await c2.PostAsJsonAsync("/me/constancias", new Peticion("Laboral"));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("SinNombramientoVigente", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Autoservicio_no_descarga_la_constancia_ajena()
    {
        var (d, inst, persona, c) = await Entorno("ca-ajena");
        var e = (await (await c.PostAsJsonAsync("/me/constancias", new Peticion("Laboral"))).Content.ReadFromJsonAsync<Emitida>())!;
        var otra = await VacSiembra.Persona(d, inst, "ca-ajena-o", null, conPrograma: false);
        var c2 = d.Cliente(await d.UsuarioPoblacion(inst, "otro@ca-ajena.test", otra), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await c2.GetAsync($"/me/constancias/{e.Id}/pdf")).StatusCode);
        Assert.DoesNotContain((await c2.GetFromJsonAsync<List<Meta>>("/me/constancias"))!, x => x.Id == e.Id);
        Assert.NotEqual(0, persona);
    }

    [Fact]
    public async Task Rh_emite_con_permiso_y_poblacion_y_403_sin_permiso()
    {
        var (d, inst, persona, _) = await Entorno("ca-rh");
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@ca-rh.test", null, ("constancias", "emitir"), ("personas", "ver.todas")), inst);
        var r = await rh.PostAsJsonAsync($"/personas/{persona}/constancias", new Peticion("Laboral"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var e = (await r.Content.ReadFromJsonAsync<Emitida>())!;
        Assert.Contains((await rh.GetFromJsonAsync<List<Meta>>($"/personas/{persona}/constancias"))!, x => x.Id == e.Id);
        var pdf = await rh.GetAsync($"/personas/{persona}/constancias/{e.Id}/pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);

        var sin = d.Cliente(await d.UsuarioPoblacion(inst, "sin@ca-rh.test", null, ("personas", "ver.todas")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.PostAsJsonAsync($"/personas/{persona}/constancias", new Peticion("Laboral"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetAsync($"/personas/{persona}/constancias")).StatusCode);
    }

    [Fact]
    public async Task Rh_fuera_de_poblacion_recibe_404()
    {
        var (d, inst, persona, _) = await Entorno("ca-pob");
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@ca-pob.test", null, ("constancias", "emitir")), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await rh.PostAsJsonAsync($"/personas/{persona}/constancias", new Peticion("Laboral"))).StatusCode);
    }

    [Fact]
    public async Task Rh_anula_y_la_verificacion_publica_pasa_a_anulada()
    {
        var (d, inst, persona, c) = await Entorno("ca-anula");
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@ca-anula.test", null, ("constancias", "emitir"), ("personas", "ver.todas")), inst);
        var e = (await (await c.PostAsJsonAsync("/me/constancias", new Peticion("Laboral"))).Content.ReadFromJsonAsync<Emitida>())!;

        Assert.Equal((HttpStatusCode)422, (await rh.PostAsJsonAsync($"/personas/{persona}/constancias/{e.Id}/anular", new Anular("  "))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync($"/personas/{persona}/constancias/{e.Id}/anular", new Anular("x"))).StatusCode);

        var anon = Anonimo();
        Assert.Equal("Vigente", (await anon.GetFromJsonAsync<JsonElement>($"/publico/constancias/{e.Codigo}")).GetProperty("estado").GetString());

        Assert.Equal(HttpStatusCode.OK, (await rh.PostAsJsonAsync($"/personas/{persona}/constancias/{e.Id}/anular", new Anular("Error de datos"))).StatusCode);
        Assert.Equal("Anulada", (await anon.GetFromJsonAsync<JsonElement>($"/publico/constancias/{e.Codigo}")).GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await rh.PostAsJsonAsync($"/personas/{persona}/constancias/{e.Id}/anular", new Anular("otra vez"))).StatusCode);
    }

    [Fact]
    public async Task Publico_devuelve_solo_campos_seguros_sin_token_y_funciona_entre_instituciones()
    {
        var (d, inst, _, c) = await Entorno("ca-pub");
        var e = (await (await c.PostAsJsonAsync("/me/constancias", new Peticion("Laboral"))).Content.ReadFromJsonAsync<Emitida>())!;

        // Anonimo (sin token): 200, no 401.
        var r = await Anonimo().GetAsync($"/publico/constancias/{e.Codigo}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        var campos = j.EnumerateObject().Select(p => p.Name).Order().ToArray();
        Assert.Equal(new[] { "estado", "fechaEmision", "huella", "institucion", "persona", "tipo" }, campos);
        Assert.Equal("Laboral", j.GetProperty("tipo").GetString());
        Assert.Equal("Vigente", j.GetProperty("estado").GetString());
        var crudo = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain(e.Numero, crudo);
        Assert.DoesNotContain("salario", crudo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("snapshot", crudo, StringComparison.OrdinalIgnoreCase);

        // Desde otra institucion (usuario autenticado de B) el codigo verifica igual: es su funcion.
        var instB = await d.Institucion("ca-pub-b");
        var cb = d.Cliente(await d.UsuarioPoblacion(instB, "b@ca-pub-b.test", null), instB);
        var rb = await cb.GetAsync($"/publico/constancias/{e.Codigo}");
        Assert.Equal(HttpStatusCode.OK, rb.StatusCode);
        Assert.Equal(crudo, await rb.Content.ReadAsStringAsync());
        Assert.NotEqual(0, inst);
    }

    [Fact]
    public async Task Publico_codigo_inexistente_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Anonimo().GetAsync("/publico/constancias/no-existe-" + Guid.NewGuid().ToString("N"))).StatusCode);
    }
}
