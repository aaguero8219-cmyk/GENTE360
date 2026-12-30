using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gente360.Pruebas.Integracion;

public class ClasificacionEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly string Hoy = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");

    private async Task<(HttpClient c, long inst)> Editor(string codigo)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var u = await datos.Usuario(inst, $"ed@{codigo}.test", permisos: ("catalogos", "editar"));
        return (datos.Cliente(u, inst), inst);
    }

    private static object Clase(string codigo, object? regimen = null, long? categoria = null, long? padre = null) =>
        new { codigo, nombre = "Clase " + codigo, estrato = "Profesional", nivelNumerico = 1, regimen = regimen ?? "ServicioCivil",
              categoriaSalarialId = categoria, claseAnchaPadreId = padre };
    private static object Especialidad(string codigo, long? clase = null) =>
        new { codigo, nombre = "Esp " + codigo, claseDePuestoId = clase };
    private static object Categoria(string codigo, object? tipo = null) =>
        new { codigoCategoria = codigo, nivelSalarial = "N1", tipo = tipo ?? "BaseMasPluses", salarioBase = 500000m };

    private static async Task<JsonElement> Leer(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>());

    [Theory]
    [InlineData("/catalogos/clases-puesto", "clase")]
    [InlineData("/catalogos/especialidades", "esp")]
    [InlineData("/catalogos/categorias-salariales", "cat")]
    public async Task Post_crea_y_get_lista_y_default_de_vigencia(string ruta, string tipo)
    {
        var (c, _) = await Editor("clas-crea-" + tipo);
        object cuerpo = tipo switch { "clase" => Clase("A1"), "esp" => Especialidad("E1"), _ => Categoria("C1") };

        var r = await c.PostAsJsonAsync(ruta, cuerpo);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creado = await Leer(r);
        var id = creado.GetProperty("id").GetInt64();
        Assert.Equal(Hoy, creado.GetProperty("vigenteDesde").GetString());

        var lista = await c.GetFromJsonAsync<List<JsonElement>>(ruta);
        Assert.Contains(lista!, x => x.GetProperty("id").GetInt64() == id);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"{ruta}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Clase_duplicada_da_409()
    {
        var (c, _) = await Editor("clas-dup-clase");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/catalogos/clases-puesto", Clase("D1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/catalogos/clases-puesto", Clase("D1"))).StatusCode);
    }

    [Fact]
    public async Task Especialidad_duplicada_da_409()
    {
        var (c, _) = await Editor("clas-dup-esp");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/catalogos/especialidades", Especialidad("D1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/catalogos/especialidades", Especialidad("D1"))).StatusCode);
    }

    [Fact]
    public async Task Categoria_duplicada_da_409()
    {
        var (c, _) = await Editor("clas-dup-cat");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/catalogos/categorias-salariales", Categoria("D1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/catalogos/categorias-salariales", Categoria("D1"))).StatusCode);
    }

    [Theory]
    [InlineData("/catalogos/clases-puesto", "clase")]
    [InlineData("/catalogos/especialidades", "esp")]
    [InlineData("/catalogos/categorias-salariales", "cat")]
    public async Task Otra_institucion_da_404_en_get_y_put(string ruta, string tipo)
    {
        var (ca, _) = await Editor("clas-x-a-" + tipo);
        var (cb, _) = await Editor("clas-x-b-" + tipo);
        object cuerpo = tipo switch { "clase" => Clase("X1"), "esp" => Especialidad("X1"), _ => Categoria("X1") };
        var id = (await Leer(await ca.PostAsJsonAsync(ruta, cuerpo))).GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync($"{ruta}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PutAsJsonAsync($"{ruta}/{id}", cuerpo)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.DeleteAsync($"{ruta}/{id}")).StatusCode);
    }

    [Theory]
    [InlineData("XXX")]
    [InlineData("1")]
    public async Task Regimen_invalido_da_400(string valor)
    {
        var (c, _) = await Editor("clas-enum-r-" + valor);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync("/catalogos/clases-puesto", Clase("R1", valor))).StatusCode);
    }

    [Theory]
    [InlineData("XXX")]
    [InlineData("1")]
    public async Task Tipo_categoria_invalido_da_400(string valor)
    {
        var (c, _) = await Editor("clas-enum-t-" + valor);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync("/catalogos/categorias-salariales", Categoria("T1", valor))).StatusCode);
    }

    [Fact]
    public async Task Codigo_categoria_limite_50_51_da_400_y_50_da_201()
    {
        var (c, _) = await Editor("clas-cod50");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync("/catalogos/categorias-salariales", new { codigoCategoria = new string('c', 51) })).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await c.PostAsJsonAsync("/catalogos/categorias-salariales", new { codigoCategoria = new string('c', 50) })).StatusCode);
    }

    [Fact]
    public async Task Codigo_y_nombre_obligatorios_dan_400()
    {
        var (c, _) = await Editor("clas-valida");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync("/catalogos/clases-puesto", new { codigo = "", nombre = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync("/catalogos/especialidades", new { codigo = "E", nombre = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync("/catalogos/categorias-salariales", new { codigoCategoria = "" })).StatusCode);
    }

    [Fact]
    public async Task Fk_de_otra_institucion_o_inexistente_da_400()
    {
        var (ca, _) = await Editor("clas-fk-a");
        var (cb, _) = await Editor("clas-fk-b");
        var catA = (await Leer(await ca.PostAsJsonAsync("/catalogos/categorias-salariales", Categoria("F1")))).GetProperty("id").GetInt64();
        var claseA = (await Leer(await ca.PostAsJsonAsync("/catalogos/clases-puesto", Clase("F1")))).GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await cb.PostAsJsonAsync("/catalogos/clases-puesto", Clase("F2", categoria: catA))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cb.PostAsJsonAsync("/catalogos/clases-puesto", Clase("F3", padre: claseA))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cb.PostAsJsonAsync("/catalogos/especialidades", Especialidad("F4", claseA))).StatusCode);
        // Misma institucion: valido.
        Assert.Equal(HttpStatusCode.Created,
            (await ca.PostAsJsonAsync("/catalogos/clases-puesto", Clase("F5", categoria: catA, padre: claseA))).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await ca.PostAsJsonAsync("/catalogos/especialidades", Especialidad("F6", claseA))).StatusCode);
    }

    [Theory]
    [InlineData("/catalogos/clases-puesto", "clase")]
    [InlineData("/catalogos/especialidades", "esp")]
    [InlineData("/catalogos/categorias-salariales", "cat")]
    public async Task Delete_es_baja_logica_y_la_fila_persiste(string ruta, string tipo)
    {
        var (c, _) = await Editor("clas-del-" + tipo);
        object cuerpo = tipo switch { "clase" => Clase("B1"), "esp" => Especialidad("B1"), _ => Categoria("B1") };
        var id = (await Leer(await c.PostAsJsonAsync(ruta, cuerpo))).GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"{ruta}/{id}")).StatusCode);

        var r = await c.GetAsync($"{ruta}/{id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.False((await Leer(r)).GetProperty("activo").GetBoolean());
    }


    [Fact]
    public async Task Longitudes_rangos_y_vigencias_invalidos_dan_400()
    {
        var (c, _) = await Editor("clas-limites");
        var largo = new string('x', 2001);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/catalogos/especialidades",
            new { codigo = "L1", nombre = "L", requisitosAcademicos = largo })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/catalogos/categorias-salariales",
            new { codigoCategoria = "L1", nivelSalarial = new string('x', 51) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/catalogos/categorias-salariales",
            new { codigoCategoria = "L2", resolucionEscala = new string('x', 501) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/catalogos/categorias-salariales",
            new { codigoCategoria = "L3", salarioBase = -1m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/catalogos/categorias-salariales",
            new { codigoCategoria = "L4", montoGlobal = 1000000000000m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/catalogos/clases-puesto",
            new { codigo = "L5", nombre = "L", vigenteDesde = "2026-05-01", vigenteHasta = "2026-04-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/catalogos/especialidades",
            new { codigo = "L6", nombre = "L", vigenteDesde = "2026-05-01", vigenteHasta = "2026-04-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/catalogos/categorias-salariales",
            new { codigoCategoria = "L7", vigenteDesde = "2026-05-01", vigenteHasta = "2026-04-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/catalogos/categorias-salariales",
            new { codigoCategoria = "L8", salarioBase = 999999999999.99m, nivelSalarial = new string('x', 50) })).StatusCode);
    }
    [Fact]
    public async Task Put_edita_campos_ricos()
    {
        var (c, _) = await Editor("clas-put");
        var id = (await Leer(await c.PostAsJsonAsync("/catalogos/clases-puesto", Clase("U1")))).GetProperty("id").GetInt64();

        var r = await c.PutAsJsonAsync($"/catalogos/clases-puesto/{id}",
            new { codigo = "U1", nombre = "Nuevo", estrato = "Tecnico", nivelNumerico = 3, regimen = "institucional", fuenteNormativa = "R-1" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await Leer(r);
        Assert.Equal("Institucional", j.GetProperty("regimen").GetString());
        Assert.Equal(3, j.GetProperty("nivelNumerico").GetInt32());
        Assert.Equal("R-1", j.GetProperty("fuenteNormativa").GetString());
    }

    [Theory]
    [InlineData("/catalogos/clases-puesto")]
    [InlineData("/catalogos/especialidades")]
    [InlineData("/catalogos/categorias-salariales")]
    public async Task Escritura_sin_permiso_da_403(string ruta)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("clas-403-" + ruta.Length);
        var sin = datos.Cliente(await datos.Usuario(inst, $"sin@clas403-{ruta.Length}.test", permisos: ("personas", "ver")), inst);

        var r = await sin.PostAsJsonAsync(ruta, new { codigo = "Z", nombre = "Z", codigoCategoria = "Z" });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    private async Task<(HttpClient c, long inst)> EditorConEscala(string codigo, bool hay)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var u = await datos.Usuario(inst, $"ed@{codigo}.test", permisos: ("catalogos", "editar"));
        return (EscalasAprobadasFalsas.Cliente(pg, u, inst, hay), inst);
    }

    [Fact]
    public async Task Categoria_guarda_y_devuelve_profesional()
    {
        var (c, _) = await Editor("clas-prof");
        var r = await c.PostAsJsonAsync("/catalogos/categorias-salariales",
            new { codigoCategoria = "P1", nivelSalarial = "N1", tipo = "BaseMasPluses", salarioBase = 500000m, profesional = true });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await Leer(r)).GetProperty("id").GetInt64();
        Assert.True((await Leer(await c.GetAsync($"/catalogos/categorias-salariales/{id}"))).GetProperty("profesional").GetBoolean());

        var put = await c.PutAsJsonAsync($"/catalogos/categorias-salariales/{id}",
            new { codigoCategoria = "P1", nivelSalarial = "N1", tipo = "BaseMasPluses", salarioBase = 500000m, profesional = false });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.False((await Leer(await c.GetAsync($"/catalogos/categorias-salariales/{id}"))).GetProperty("profesional").GetBoolean());
    }

    [Fact]
    public async Task Sin_escala_aprobada_los_montos_se_editan_como_hoy()
    {
        var (c, _) = await EditorConEscala("clas-sinesc", false);
        var id = (await Leer(await c.PostAsJsonAsync("/catalogos/categorias-salariales", Categoria("S1")))).GetProperty("id").GetInt64();
        var put = await c.PutAsJsonAsync($"/catalogos/categorias-salariales/{id}",
            new { codigoCategoria = "S1", nivelSalarial = "N1", tipo = "BaseMasPluses", salarioBase = 600000m });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(600000m, (await Leer(put)).GetProperty("salarioBase").GetDecimal());
    }

    [Fact]
    public async Task Con_escala_aprobada_editar_montos_responde_monto_por_escala()
    {
        var (c, _) = await EditorConEscala("clas-conesc", true);
        var alta = await c.PostAsJsonAsync("/catalogos/categorias-salariales", Categoria("E1"));
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var id = (await Leer(alta)).GetProperty("id").GetInt64();

        var cambia = await c.PutAsJsonAsync($"/catalogos/categorias-salariales/{id}",
            new { codigoCategoria = "E1", nivelSalarial = "N1", tipo = "BaseMasPluses", salarioBase = 600000m });
        Assert.Equal(HttpStatusCode.Conflict, cambia.StatusCode);
        Assert.Equal("monto_por_escala", (await Leer(cambia)).GetProperty("codigo").GetString());

        var igual = await c.PutAsJsonAsync($"/catalogos/categorias-salariales/{id}",
            new { codigoCategoria = "E1", nivelSalarial = "N2", tipo = "BaseMasPluses", salarioBase = 500000m });
        Assert.Equal(HttpStatusCode.OK, igual.StatusCode);
    }
}
