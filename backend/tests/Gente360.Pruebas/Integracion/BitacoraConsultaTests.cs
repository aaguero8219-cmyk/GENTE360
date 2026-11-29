using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Seguridad;

namespace Gente360.Pruebas.Integracion;

public class BitacoraConsultaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private async Task Sembrar(long institucionId, long usuarioId, string marca, int n)
    {
        await using var db = new DatosTenant(pg).Admin();
        for (var i = 0; i < n; i++)
            db.Bitacora.Add(new Bitacora
            {
                InstitucionId = institucionId, UsuarioId = usuarioId, Accion = "accion-" + marca,
                Entidad = "ent-" + marca, EntidadId = i.ToString(), ValorNuevo = "v-" + marca,
                Fecha = DateTimeOffset.UtcNow.AddMinutes(-n + i),
            });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Bitacora_lista_las_propias_y_no_fuga_la_de_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("bit-a");
        var b = await d.Institucion("bit-b");
        var ua = await d.Usuario(a, "lector@bit-a.test", permisos: ("bitacora", "ver"));
        var ub = await d.Usuario(b, "lector@bit-b.test", permisos: ("bitacora", "ver"));
        await Sembrar(a, ua, "MARCAAAA", 3);
        await Sembrar(b, ub, "MARCABBB", 2);

        var r = await d.Cliente(ua, a).GetAsync("/bitacora?tamano=50");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cuerpo = await r.Content.ReadAsStringAsync();
        var json = JsonDocument.Parse(cuerpo).RootElement;
        Assert.DoesNotContain("MARCABBB", cuerpo, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MARCAAAA", cuerpo, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, json.GetProperty("items").GetArrayLength());
        Assert.Equal(3, json.GetProperty("total").GetInt32());
        // orden por fecha descendente
        var fechas = json.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("fecha").GetDateTimeOffset()).ToList();
        Assert.Equal(fechas.OrderByDescending(x => x), fechas);
    }

    [Fact]
    public async Task Bitacora_sin_permiso_da_403_y_admin_puede()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("bit-perm");
        var sin = await d.Usuario(i, "sin@bit-perm.test", permisos: ("catalogos", "editar"));
        var admin = await d.Usuario(i, "adm@bit-perm.test", admin: true);

        Assert.Equal(HttpStatusCode.Forbidden, (await d.Cliente(sin, i).GetAsync("/bitacora")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await d.Cliente(admin, i).GetAsync("/bitacora")).StatusCode);
    }

    [Fact]
    public async Task Bitacora_pagina_y_filtra_por_entidad()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("bit-pag");
        var u = await d.Usuario(i, "l@bit-pag.test", permisos: ("bitacora", "ver"));
        await Sembrar(i, u, "PAGX", 5);
        var c = d.Cliente(u, i);

        var p = await c.GetFromJsonAsync<JsonElement>("/bitacora?pagina=2&tamano=2&entidad=ent-PAGX");
        Assert.Equal(2, p.GetProperty("items").GetArrayLength());
        Assert.Equal(5, p.GetProperty("total").GetInt32());
        var vacio = await c.GetFromJsonAsync<JsonElement>("/bitacora?entidad=no-existe");
        Assert.Equal(0, vacio.GetProperty("total").GetInt32());
    }
}
