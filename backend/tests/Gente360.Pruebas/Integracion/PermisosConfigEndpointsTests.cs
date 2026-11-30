using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Permisos;

namespace Gente360.Pruebas.Integracion;

public class PermisosConfigEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/permisos/config/tipos";

    private record Alta(string? Nombre, string? Codigo, bool? ConGoce, string? UnidadMedida, bool? AfectaAntiguedad,
        decimal? TopeAnual, bool? RequiereJustificacion, bool? Activo);
    private record Dto(long Id, string Nombre, string Codigo, bool ConGoce, string UnidadMedida, bool AfectaAntiguedad,
        decimal? TopeAnual, bool RequiereJustificacion, bool Activo);

    private async Task<(DatosTenant D, long Inst, HttpClient C)> Entorno(string codigo, bool permiso = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = permiso
            ? await d.Usuario(inst, "c@" + codigo + ".test", permisos: ("permisos", "configurar"))
            : await d.Usuario(inst, "c@" + codigo + ".test");
        return (d, inst, d.Cliente(u, inst));
    }

    private static Alta Tipo(string nombre = "Cita medica", string codigo = "CITA", bool goce = true, string unidad = "Horas",
        bool antig = false, decimal? tope = null) =>
        new(nombre, codigo, goce, unidad, antig, tope, false, null);

    [Fact]
    public async Task Crea_tipo_valido_201_lista_y_expone_enum_como_string()
    {
        var (_, _, c) = await Entorno("pc-ok");
        var r = await c.PostAsJsonAsync(Ruta, Tipo(tope: 16));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<Dto>())!;
        Assert.Equal("Horas", dto.UnidadMedida);
        Assert.True(dto.Activo);
        var lista = await c.GetFromJsonAsync<List<Dto>>(Ruta);
        Assert.Contains(lista!, t => t.Id == dto.Id && t.TopeAnual == 16);
    }

    [Theory]
    [InlineData("Horas", false)]
    [InlineData("Dias", true)]
    [InlineData("Horas", true)]
    public async Task Invariante_afecta_antiguedad_solo_dias_sin_goce_da_400(string unidad, bool goce)
    {
        var (_, _, c) = await Entorno("pc-inv-" + unidad + goce);
        var r = await c.PostAsJsonAsync(Ruta, Tipo(unidad: unidad, goce: goce, antig: true));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Afecta_antiguedad_con_dias_sin_goce_es_valido_y_put_tambien_valida_invariante()
    {
        var (_, _, c) = await Entorno("pc-inv-put");
        var r = await c.PostAsJsonAsync(Ruta, Tipo("Licencia sin goce", "LSG", goce: false, unidad: "Dias", antig: true));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<Dto>())!.Id;
        var put = await c.PutAsJsonAsync($"{Ruta}/{id}", Tipo("Licencia sin goce", "LSG", goce: true, unidad: "Dias", antig: true));
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
    }

    [Fact]
    public async Task Tope_negativo_da_400()
    {
        var (_, _, c) = await Entorno("pc-tope");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(Ruta, Tipo(tope: -1))).StatusCode);
    }

    [Fact]
    public async Task Nombre_o_codigo_duplicado_da_409_y_put_puede_conservar_los_suyos()
    {
        var (_, _, c) = await Entorno("pc-dup");
        var r = await c.PostAsJsonAsync(Ruta, Tipo("A", "AAA"));
        var a = (await r.Content.ReadFromJsonAsync<Dto>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Ruta, Tipo("A", "BBB"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Ruta, Tipo("B", "AAA"))).StatusCode);
        var b = (await (await c.PostAsJsonAsync(Ruta, Tipo("B", "BBB"))).Content.ReadFromJsonAsync<Dto>())!;
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"{Ruta}/{a.Id}", Tipo("A", "AAA", tope: 5))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"{Ruta}/{b.Id}", Tipo("A", "BBB"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"{Ruta}/{b.Id}", Tipo("B", "AAA"))).StatusCode);
    }

    [Fact]
    public async Task Put_desactiva_y_soloActivos_lo_oculta()
    {
        var (_, _, c) = await Entorno("pc-des");
        var id = (await (await c.PostAsJsonAsync(Ruta, Tipo())).Content.ReadFromJsonAsync<Dto>())!.Id;
        var put = await c.PutAsJsonAsync($"{Ruta}/{id}", Tipo() with { Activo = false });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.False((await put.Content.ReadFromJsonAsync<Dto>())!.Activo);
        Assert.DoesNotContain((await c.GetFromJsonAsync<List<Dto>>(Ruta + "?soloActivos=true"))!, t => t.Id == id);
        Assert.Contains((await c.GetFromJsonAsync<List<Dto>>(Ruta))!, t => t.Id == id && !t.Activo);
    }

    [Fact]
    public async Task Sin_permiso_escritura_da_403()
    {
        var (_, _, c) = await Entorno("pc-403", permiso: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync(Ruta, Tipo())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(Ruta + "/1", Tipo())).StatusCode);
    }

    [Fact]
    public async Task Sin_permiso_GET_da_403()
    {
        var (_, _, c) = await Entorno("pc-403g", permiso: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(Ruta)).StatusCode);
    }

    [Fact]
    public async Task Put_de_tipo_de_otra_institucion_da_404()
    {
        var (_, _, ca) = await Entorno("pc-xa");
        var (_, _, cb) = await Entorno("pc-xb");
        var idB = (await (await cb.PostAsJsonAsync(Ruta, Tipo())).Content.ReadFromJsonAsync<Dto>())!.Id;
        Assert.Equal(HttpStatusCode.NotFound, (await ca.PutAsJsonAsync($"{Ruta}/{idB}", Tipo())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ca.PutAsJsonAsync($"{Ruta}/999999", Tipo())).StatusCode);
    }
}
