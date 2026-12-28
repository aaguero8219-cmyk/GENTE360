using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 1: permisos carrera.*, parametros por institucion y activacion del modulo.</summary>
public class ParametrosCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/carrera/parametros";

    private async Task<(HttpClient c, long inst, DatosTenant d)> Configurador(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await d.Usuario(inst, $"c@{codigo}.test", permisos: ("carrera", "configurar"));
        return (d.Cliente(u, inst), inst, d);
    }

    [Fact]
    public async Task Permisos_carrera_sembrados()
    {
        await using var admin = new DatosTenant(pg).Admin();
        foreach (var a in new[] { "ver", "gestionar", "resolver", "configurar" })
            Assert.True(await admin.Permisos.AnyAsync(p => p.Recurso == "carrera" && p.Accion == a), a);
    }

    [Fact]
    public async Task ParametrosCarrera_activar_exige_regimen_y_siembra_tabla_para_revision()
    {
        var (c, inst, d) = await Configurador("carr-act");

        var inicial = await c.GetFromJsonAsync<JsonElement>(Ruta);
        Assert.Equal("Inactivo", inicial.GetProperty("modoActivacion").GetString());
        Assert.Equal(new[] { 180, 90, 30 }, inicial.GetProperty("diasAviso").EnumerateArray().Select(x => x.GetInt32()).ToArray());
        Assert.Equal("2018-12-04", inicial.GetProperty("fechaCorteLey9635").GetString());
        Assert.Equal(6, inicial.GetProperty("mesesValidezSalarioReferencia").GetInt32());

        // Completo sin regimen -> 422.
        var sinRegimen = await c.PutAsJsonAsync(Ruta, new { modoActivacion = "Completo", regimen = (string?)null });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sinRegimen.StatusCode);

        var ok = await c.PutAsJsonAsync(Ruta, new { modoActivacion = "Completo", regimen = "ServicioCivil", diasAviso = new[] { 120, 60 }, mesesValidezSalarioReferencia = 12 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var tras = await c.GetFromJsonAsync<JsonElement>(Ruta);
        Assert.Equal("Completo", tras.GetProperty("modoActivacion").GetString());
        Assert.Equal("ServicioCivil", tras.GetProperty("regimen").GetString());
        Assert.Equal(new[] { 120, 60 }, tras.GetProperty("diasAviso").EnumerateArray().Select(x => x.GetInt32()).ToArray());

        await using var db = d.Admin();
        var fila = await db.ParametrosCarrera.SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal(ModoActivacionCarrera.Completo, fila.ModoActivacion);
        Assert.Equal(RegimenCarrera.ServicioCivil, fila.Regimen);
        Assert.Equal(12, fila.MesesValidezSalarioReferencia);
    }

    [Fact]
    public async Task Put_sin_permiso_da_403_pero_get_lee()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("carr-403");
        var u = await d.Usuario(inst, "l@carr-403.test");
        var c = d.Cliente(u, inst);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(Ruta, new { modoActivacion = "SoloHistorico" })).StatusCode);
    }

    [Fact]
    public async Task ParametrosCarrera_aislada_por_institucion()
    {
        var (ca, _, _) = await Configurador("carr-rls-a");
        var (cb, _, _) = await Configurador("carr-rls-b");
        Assert.Equal(HttpStatusCode.OK, (await ca.PutAsJsonAsync(Ruta, new { modoActivacion = "SoloHistorico" })).StatusCode);
        var b = await cb.GetFromJsonAsync<JsonElement>(Ruta);
        Assert.Equal("Inactivo", b.GetProperty("modoActivacion").GetString());
    }

    [Fact]
    public async Task Rls_policy_y_grant_a_nivel_de_tabla_con_el_rol_de_la_app()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("carr-tab-a");
        var b = await d.Institucion("carr-tab-b");
        await using (var db = d.Admin())
        {
            db.ParametrosCarrera.AddRange(
                new ParametrosCarrera { InstitucionId = a, ModoActivacion = ModoActivacionCarrera.SoloHistorico },
                new ParametrosCarrera { InstitucionId = b, ModoActivacion = ModoActivacionCarrera.Inactivo });
            await db.SaveChangesAsync();
        }
        foreach (var inst in new[] { a, b })
        {
            await using var cn = new Npgsql.NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new Npgsql.NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
            { set.Parameters.AddWithValue("i", inst.ToString()); await set.ExecuteScalarAsync(); }
            await using var cmd = new Npgsql.NpgsqlCommand("SELECT count(*)::int FROM parametros_carrera", cn);
            Assert.Equal(1, (int)(await cmd.ExecuteScalarAsync())!);
        }
        await using var cn2 = new Npgsql.NpgsqlConnection(pg.CadenaApp);
        await cn2.OpenAsync();
        await using var pol = new Npgsql.NpgsqlCommand("SELECT count(*)::int FROM pg_policies WHERE tablename='parametros_carrera' AND policyname='aislamiento_institucion'", cn2);
        Assert.Equal(1, (int)(await pol.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Una_sola_fila_por_institucion_a_nivel_de_base()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("carr-uq");
        await using var db = d.Admin();
        db.ParametrosCarrera.Add(new ParametrosCarrera { InstitucionId = inst });
        await db.SaveChangesAsync();
        await using var db2 = d.Admin();
        db2.ParametrosCarrera.Add(new ParametrosCarrera { InstitucionId = inst });
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }
}
