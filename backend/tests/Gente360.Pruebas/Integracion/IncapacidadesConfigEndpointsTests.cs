using System.Net;
using System.Net.Http.Json;

namespace Gente360.Pruebas.Integracion;

public class IncapacidadesConfigEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/incapacidades/config/tipos";

    private record Alta(string? Nombre, string? Codigo, string? Emisora, decimal? PorcentajeSubsidio, int? DiasComplemento,
        bool? CuentaAntiguedad, bool? Activo);
    private record Dto(long Id, string Nombre, string Codigo, string Emisora, decimal? PorcentajeSubsidio, int? DiasComplemento,
        bool CuentaAntiguedad, bool Activo);

    private async Task<HttpClient> Entorno(string codigo, bool permiso = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = permiso
            ? await d.Usuario(inst, "c@" + codigo + ".test", permisos: ("incapacidades", "configurar"))
            : await d.Usuario(inst, "c@" + codigo + ".test");
        return d.Cliente(u, inst);
    }

    private static Alta Tipo(string nombre = "Enfermedad CCSS", string codigo = "ENF", string emisora = "CCSS",
        decimal? pct = 60, int? dias = null, bool cuenta = true) =>
        new(nombre, codigo, emisora, pct, dias, cuenta, null);

    [Fact]
    public async Task Crea_tipo_201_y_expone_emisora_como_string()
    {
        var c = await Entorno("ic-ok");
        var r = await c.PostAsJsonAsync(Ruta, Tipo(dias: 3));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<Dto>())!;
        Assert.Equal("CCSS", dto.Emisora);
        Assert.True(dto.Activo);
        var lista = await c.GetFromJsonAsync<List<Dto>>(Ruta);
        Assert.Contains(lista!, t => t.Id == dto.Id && t.DiasComplemento == 3);
    }

    [Fact]
    public async Task Nombre_o_codigo_duplicado_da_409()
    {
        var c = await Entorno("ic-dup");
        var a = (await (await c.PostAsJsonAsync(Ruta, Tipo("A", "AAA"))).Content.ReadFromJsonAsync<Dto>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Ruta, Tipo("A", "BBB"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Ruta, Tipo("B", "AAA"))).StatusCode);
        var b = (await (await c.PostAsJsonAsync(Ruta, Tipo("B", "BBB"))).Content.ReadFromJsonAsync<Dto>())!;
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"{Ruta}/{a.Id}", Tipo("A", "AAA", pct: 50))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"{Ruta}/{b.Id}", Tipo("A", "BBB"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"{Ruta}/{b.Id}", Tipo("B", "AAA"))).StatusCode);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100.5)]
    public async Task Porcentaje_fuera_de_rango_da_400(double pct)
    {
        var c = await Entorno("ic-pct-" + pct);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(Ruta, Tipo(pct: (decimal)pct))).StatusCode);
    }

    [Fact]
    public async Task Porcentaje_en_limites_0_y_100_es_valido()
    {
        var c = await Entorno("ic-pct-lim");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(Ruta, Tipo("Z", "Z0", pct: 0))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(Ruta, Tipo("C", "C100", pct: 100))).StatusCode);
    }

    [Fact]
    public async Task Dias_complemento_negativo_da_400()
    {
        var c = await Entorno("ic-dias");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(Ruta, Tipo(dias: -1))).StatusCode);
    }

    [Theory]
    [InlineData("XYZ")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Emisora_invalida_da_400(string? emisora)
    {
        var c = await Entorno("ic-emi-" + (emisora ?? "nul"));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(Ruta, Tipo(emisora: emisora!))).StatusCode);
    }

    [Fact]
    public async Task Put_desactiva_y_soloActivos_lo_oculta()
    {
        var c = await Entorno("ic-des");
        var id = (await (await c.PostAsJsonAsync(Ruta, Tipo())).Content.ReadFromJsonAsync<Dto>())!.Id;
        var put = await c.PutAsJsonAsync($"{Ruta}/{id}", Tipo() with { Activo = false });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.False((await put.Content.ReadFromJsonAsync<Dto>())!.Activo);
        Assert.DoesNotContain((await c.GetFromJsonAsync<List<Dto>>(Ruta + "?soloActivos=true"))!, t => t.Id == id);
        Assert.Contains((await c.GetFromJsonAsync<List<Dto>>(Ruta))!, t => t.Id == id && !t.Activo);
    }

    [Fact]
    public async Task Sin_permiso_todos_los_verbos_dan_403()
    {
        var c = await Entorno("ic-403", permiso: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync(Ruta, Tipo())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(Ruta + "/1", Tipo())).StatusCode);
    }

    [Fact]
    public async Task Put_de_tipo_de_otra_institucion_da_404()
    {
        var ca = await Entorno("ic-xa");
        var cb = await Entorno("ic-xb");
        var idB = (await (await cb.PostAsJsonAsync(Ruta, Tipo())).Content.ReadFromJsonAsync<Dto>())!.Id;
        Assert.Equal(HttpStatusCode.NotFound, (await ca.PutAsJsonAsync($"{Ruta}/{idB}", Tipo())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ca.PutAsJsonAsync($"{Ruta}/999999", Tipo())).StatusCode);
    }
}
