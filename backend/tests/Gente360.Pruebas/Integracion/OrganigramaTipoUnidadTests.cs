using System.Net;
using System.Net.Http.Json;

namespace Gente360.Pruebas.Integracion;

public class OrganigramaTipoUnidadTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record TipoUnidadDto(long Id, string Codigo, string Nombre, int NivelDefault, int Orden, bool Activo);
    private record Alta(string Codigo, string Nombre, int? NivelDefault, int? Orden, bool? Activo);

    private async Task<(HttpClient Gestor, HttpClient SinPermiso)> Clientes(string codigo)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var g = await datos.Usuario(inst, $"g@{codigo}.test", permisos: ("organigrama", "gestionar"));
        var s = await datos.Usuario(inst, $"s@{codigo}.test", permisos: ("personas", "ver"));
        return (datos.Cliente(g, inst), datos.Cliente(s, inst));
    }

    [Fact]
    public async Task Alta_con_permiso_y_listado()
    {
        var (c, _) = await Clientes("org-alta");
        var r = await c.PostAsJsonAsync("/organigrama/tipos-unidad", new Alta("DIR", "Direcci\u00f3n", 1, 2, null));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creado = (await r.Content.ReadFromJsonAsync<TipoUnidadDto>())!;
        Assert.Equal(1, creado.NivelDefault);
        Assert.True(creado.Activo);
        var lista = await c.GetFromJsonAsync<List<TipoUnidadDto>>("/organigrama/tipos-unidad");
        Assert.Contains(lista!, t => t.Id == creado.Id && t.Codigo == "DIR");
    }

    [Fact]
    public async Task Alta_sin_permiso_es_403_y_lectura_libre()
    {
        var (_, s) = await Clientes("org-403");
        var r = await s.PostAsJsonAsync("/organigrama/tipos-unidad", new Alta("X", "X", 0, 0, null));
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s.GetAsync("/organigrama/tipos-unidad")).StatusCode);
    }

    [Fact]
    public async Task Put_actualiza_nombre_y_orden()
    {
        var (c, _) = await Clientes("org-put");
        var id = (await (await c.PostAsJsonAsync("/organigrama/tipos-unidad", new Alta("DEP", "Dep", 2, 1, null)))
            .Content.ReadFromJsonAsync<TipoUnidadDto>())!.Id;
        var r = await c.PutAsJsonAsync($"/organigrama/tipos-unidad/{id}", new Alta("DEP", "Departamento", 2, 7, null));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<TipoUnidadDto>())!;
        Assert.Equal("Departamento", dto.Nombre);
        Assert.Equal(7, dto.Orden);
    }

    [Fact]
    public async Task Delete_es_baja_logica()
    {
        var (c, _) = await Clientes("org-del");
        var id = (await (await c.PostAsJsonAsync("/organigrama/tipos-unidad", new Alta("PRO", "Proceso", 4, 5, null)))
            .Content.ReadFromJsonAsync<TipoUnidadDto>())!.Id;
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/organigrama/tipos-unidad/{id}")).StatusCode);
        var lista = await c.GetFromJsonAsync<List<TipoUnidadDto>>("/organigrama/tipos-unidad");
        Assert.False(lista!.Single(t => t.Id == id).Activo);
    }

    [Fact]
    public async Task Codigo_duplicado_es_409()
    {
        var (c, _) = await Clientes("org-dup");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/organigrama/tipos-unidad", new Alta("UNI", "Uno", 3, 1, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/organigrama/tipos-unidad", new Alta("UNI", "Dos", 3, 2, null))).StatusCode);
    }

    [Fact]
    public async Task Put_y_delete_de_otra_institucion_son_404()
    {
        var (a, _) = await Clientes("org-ten-a");
        var (b, _) = await Clientes("org-ten-b");
        var id = (await (await a.PostAsJsonAsync("/organigrama/tipos-unidad", new Alta("T1", "Uno", 1, 1, null)))
            .Content.ReadFromJsonAsync<TipoUnidadDto>())!.Id;
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsJsonAsync($"/organigrama/tipos-unidad/{id}", new Alta("T1", "Hack", 1, 1, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/organigrama/tipos-unidad/{id}")).StatusCode);
        var lista = await a.GetFromJsonAsync<List<TipoUnidadDto>>("/organigrama/tipos-unidad");
        var t = lista!.Single(x => x.Id == id);
        Assert.Equal("Uno", t.Nombre);
        Assert.True(t.Activo);
    }

    [Theory]
    [InlineData("V1", "Nombre", -1)]
    [InlineData("V2", "Nombre", 21)]
    [InlineData("", "Nombre", 1)]
    [InlineData("V4", "", 1)]
    public async Task Alta_invalida_es_400(string codigo, string nombre, int nivel)
    {
        var (c, _) = await Clientes("org-val-" + Guid.NewGuid().ToString("N")[..8]);
        var r = await c.PostAsJsonAsync("/organigrama/tipos-unidad", new Alta(codigo, nombre, nivel, 0, null));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
