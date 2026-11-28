using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Infraestructura.Semilla;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

public class ParametrizacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Parametrizacion_marca_se_guarda_y_lee()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("par-marca");
        var admin = await datos.Usuario(inst, "adm@marca.test", admin: true);
        var c = datos.Cliente(admin, inst);

        var put = await c.PutAsJsonAsync("/parametrizacion/marca", new { colorPrimario = "#1D2958", logo = "logo.svg" });
        var get = await c.GetFromJsonAsync<JsonElement>("/parametrizacion/marca");

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal("#1D2958", get.GetProperty("colorPrimario").GetString());
    }

    [Fact]
    public async Task Terminologia_y_modulos_se_guardan_y_leen_y_son_por_institucion()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("par-a");
        var b = await datos.Institucion("par-b");
        var ca = datos.Cliente(await datos.Usuario(a, "adm@a.test", admin: true), a);
        var cb = datos.Cliente(await datos.Usuario(b, "adm@b.test", admin: true), b);

        Assert.Equal(HttpStatusCode.OK, (await ca.PutAsJsonAsync("/parametrizacion/terminologia", new { persona = "Colaborador" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ca.PutAsJsonAsync("/parametrizacion/modulos", new[] { "expediente", "horas-extra" })).StatusCode);

        var term = await ca.GetFromJsonAsync<JsonElement>("/parametrizacion/terminologia");
        var mods = await ca.GetFromJsonAsync<JsonElement>("/parametrizacion/modulos");
        var termB = await cb.GetFromJsonAsync<JsonElement>("/parametrizacion/terminologia");

        Assert.Equal("Colaborador", term.GetProperty("persona").GetString());
        Assert.Equal(2, mods.GetArrayLength());
        Assert.False(termB.TryGetProperty("persona", out _));
    }

    [Fact]
    public async Task Parametrizacion_requiere_admin_de_institucion()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("par-403");
        var noAdmin = await datos.Usuario(inst, "no@adm.test", permisos: ("catalogos", "editar"));
        var c = datos.Cliente(noAdmin, inst);

        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/parametrizacion/marca")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync("/parametrizacion/marca", new { x = 1 })).StatusCode);
    }

    [Fact]
    public async Task Parametrizacion_valida_la_forma_del_json()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("par-forma");
        var c = datos.Cliente(await datos.Usuario(inst, "adm@forma.test", admin: true), inst);

        // modulos debe ser arreglo; marca/terminologia deben ser objeto.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/parametrizacion/modulos", new { a = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/parametrizacion/marca", new[] { 1 })).StatusCode);
    }

    private async Task<long[]> Contar()
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        async Task<long> N(string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, cn);
            return (long)(await cmd.ExecuteScalarAsync())!;
        }
        return
        [
            await N("SELECT count(*) FROM pais"),
            await N("SELECT count(*) FROM nivel_academico"),
            await N("SELECT count(*) FROM institucion_educativa"),
            await N("SELECT count(*) FROM institucion WHERE codigo = 'ifam'"),
            await N("SELECT count(*) FROM usuario WHERE correo IN ('admin@gente360.dev','admin@ifam.dev')"),
            await N("SELECT count(*) FROM rol WHERE nombre IN ('admin_plataforma','admin')"),
        ];
    }

    [Fact]
    public async Task Semilla_es_idempotente()
    {
        var ruta = Path.Combine(Path.GetTempPath(), "g360-semilla-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta);
            var primera = await Contar();
            var texto1 = File.Exists(ruta) ? File.ReadAllText(ruta) : null;
            var creadosSegunda = await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta);
            var segunda = await Contar();

            Assert.Equal(primera, segunda);
            Assert.True(primera[0] > 0 && primera[1] > 0 && primera[2] > 0);
            Assert.Equal(1, primera[3]);
            Assert.Equal(2, primera[4]);
            Assert.Equal(2, primera[5]);
            // La segunda corrida no crea usuarios ni reescribe las credenciales ya entregadas.
            Assert.Equal(0, creadosSegunda);
            Assert.Equal(texto1, File.Exists(ruta) ? File.ReadAllText(ruta) : null);
        }
        finally { File.Delete(ruta); }
    }

    [Fact]
    public async Task Semilla_deja_usuarios_admin_con_hash_y_roles_correctos()
    {
        var ruta = Path.Combine(Path.GetTempPath(), "g360-semilla-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            await Sembrador.EjecutarAsync(pg.CadenaAdmin, ruta);
            await using var db = new DatosTenant(pg).Admin();
            var admin = await db.Usuarios.Include(u => u.Roles).ThenInclude(r => r.Rol)
                .SingleAsync(u => u.Correo == "admin@ifam.dev");
            var plataforma = await db.Usuarios.Include(u => u.Roles).ThenInclude(r => r.Rol)
                .SingleAsync(u => u.Correo == "admin@gente360.dev");

            Assert.Null(plataforma.InstitucionId);
            Assert.NotNull(admin.InstitucionId);
            Assert.Contains(admin.Roles, r => r.Rol.EsAdmin);
            Assert.Contains(plataforma.Roles, r => r.Rol.EsAdmin && r.Rol.InstitucionId == null);
            Assert.StartsWith("$2", admin.ContrasenaHash);
        }
        finally { File.Delete(ruta); }
    }
}
