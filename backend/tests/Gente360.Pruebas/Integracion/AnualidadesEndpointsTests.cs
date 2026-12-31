using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente.Anualidades;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

public class AnualidadesEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record E(DatosTenant D, long Inst, long Persona, HttpClient Rh, HttpClient Aprueba);

    private async Task<E> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var p = await VacSiembra.Persona(d, inst, codigo, null);
        var rh = await d.UsuarioPoblacion(inst, $"rh@{codigo}.test", null, ("expediente", "ver"), ("personas", "ver.todas"), ("anualidades", "gestionar"), ("anualidades", "aprobar"));
        var ap = await d.UsuarioPoblacion(inst, $"ap@{codigo}.test", null, ("expediente", "ver"), ("personas", "ver.todas"), ("anualidades", "aprobar"));
        return new(d, inst, p, d.Cliente(rh, inst), d.Cliente(ap, inst));
    }

    private static object Propia(int primero, int cantidad) => new { origen = "Institucion", primerAnio = primero, cantidad, rige = "2023-01-01", resolucion = "TH-01-2023" };
    private static object Externa(string desde, string hasta, int cantidad, string entidad = "Municipalidad de prueba") =>
        new { origen = "OtraInstitucion", entidad, desde, hasta, cantidad, rige = "2020-01-01", resolucion = "TH-02-2020" };

    private static async Task<JsonElement> Leer(HttpClient c, string ruta)
    {
        var r = await c.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static async Task<long> Alta(HttpClient c, long persona, object a)
    {
        var r = await c.PostAsJsonAsync($"/personas/{persona}/anualidades", a);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt64();
    }

    [Fact]
    public async Task Muestra_vacaciones_vigentes_anios_de_servicio_y_reconocidas()
    {
        var e = await Entorno("an-ver");
        var propia = await Alta(e.Rh, e.Persona, Propia(1, 2));
        var externa = await Alta(e.Rh, e.Persona, Externa("2015-01-01", "2017-12-31", 3));
        var antes = await Leer(e.Rh, $"/personas/{e.Persona}/periodos");
        Assert.Equal(0, antes.GetProperty("reconocidasOtras").GetInt32());
        Assert.Equal("PorAprobar", antes.GetProperty("institucion").GetProperty("anios")[0].GetProperty("situacion").GetString());

        foreach (var id in new[] { propia, externa })
            Assert.Equal(HttpStatusCode.NoContent, (await e.Aprueba.PostAsJsonAsync($"/personas/{e.Persona}/anualidades/{id}/aprobar", new { })).StatusCode);

        var x = await Leer(e.Rh, $"/personas/{e.Persona}/periodos");
        Assert.Equal(3, x.GetProperty("reconocidasOtras").GetInt32());
        Assert.Equal(2, x.GetProperty("institucion").GetProperty("reconocidas").GetInt32());
        var anios = x.GetProperty("institucion").GetProperty("anios").EnumerateArray().ToList();
        Assert.Equal(anios.Count - 1, x.GetProperty("institucion").GetProperty("cumplidas").GetInt32());
        Assert.Equal("EnCurso", anios[^1].GetProperty("situacion").GetString());
        Assert.True(x.GetProperty("vacaciones").GetProperty("tienePrograma").GetBoolean());
        Assert.NotEmpty(x.GetProperty("vacaciones").GetProperty("vigentes").EnumerateArray());
    }

    [Fact]
    public async Task Quien_registra_no_aprueba_y_no_se_resuelve_dos_veces()
    {
        var e = await Entorno("an-sep");
        var id = await Alta(e.Rh, e.Persona, Propia(1, 1));
        Assert.Equal(HttpStatusCode.Conflict, (await e.Rh.PostAsJsonAsync($"/personas/{e.Persona}/anualidades/{id}/aprobar", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Aprueba.PostAsJsonAsync($"/personas/{e.Persona}/anualidades/{id}/rechazar", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await e.Aprueba.PostAsJsonAsync($"/personas/{e.Persona}/anualidades/{id}/rechazar", new { motivo = "Falta respaldo" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await e.Aprueba.PostAsJsonAsync($"/personas/{e.Persona}/anualidades/{id}/aprobar", new { })).StatusCode);
        // Rechazado deja libre el anio para registrarlo de nuevo.
        await Alta(e.Rh, e.Persona, Propia(1, 1));
        await using var db = e.D.Admin();
        Assert.Equal(1, await db.Bitacora.CountAsync(b => b.InstitucionId == e.Inst && b.Accion == "anualidad_rechazado"));
    }

    [Fact]
    public async Task Rechaza_traslapes_excesos_y_fechas_invalidas()
    {
        var e = await Entorno("an-val");
        await Alta(e.Rh, e.Persona, Propia(2, 2));
        await Alta(e.Rh, e.Persona, Externa("2015-01-01", "2016-12-31", 2));
        async Task Espera(HttpStatusCode codigo, object a) =>
            Assert.Equal(codigo, (await e.Rh.PostAsJsonAsync($"/personas/{e.Persona}/anualidades", a)).StatusCode);
        await Espera(HttpStatusCode.Conflict, Propia(3, 1));
        await Espera(HttpStatusCode.Conflict, Externa("2016-12-31", "2017-12-30", 1));
        await Espera(HttpStatusCode.BadRequest, Propia(1, 60));
        await Espera(HttpStatusCode.BadRequest, Externa("2010-01-01", "2010-12-31", 2));
        await Espera(HttpStatusCode.BadRequest, Externa("2012-01-01", "2011-01-01", 1));
        await Espera(HttpStatusCode.BadRequest, Externa("2010-01-01", "2010-12-31", 1, " "));
        await Espera(HttpStatusCode.BadRequest, new { origen = "Institucion", primerAnio = 4, cantidad = 1, rige = "2023-12-31", resolucion = "x" });
        await Espera(HttpStatusCode.BadRequest, new { origen = "OtraInstitucion", entidad = "Y", desde = "2017-06-01", hasta = "2018-05-31", cantidad = 1, rige = "2018-05-31", resolucion = "x" });
        await Espera(HttpStatusCode.BadRequest, new { origen = "7", primerAnio = 1, cantidad = 1, rige = "2023-01-01", resolucion = "x" });
    }

    [Fact]
    public async Task Altas_simultaneas_del_mismo_anio_dejan_un_solo_registro()
    {
        var e = await Entorno("an-con");
        var r = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => e.Rh.PostAsJsonAsync($"/personas/{e.Persona}/anualidades", Propia(1, 1))));
        Assert.Equal(1, r.Count(x => x.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, r.Count(x => x.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Permisos_alcance_y_expediente_propio()
    {
        var e = await Entorno("an-per");
        var ver = e.D.Cliente(await e.D.UsuarioPoblacion(e.Inst, "ver@an-per.test", null, ("expediente", "ver"), ("personas", "ver.todas")), e.Inst);
        var sinAlcance = e.D.Cliente(await e.D.UsuarioPoblacion(e.Inst, "alc@an-per.test", null, ("expediente", "ver"), ("anualidades", "gestionar")), e.Inst);
        var propio = e.D.Cliente(await e.D.UsuarioPoblacion(e.Inst, "yo@an-per.test", e.Persona, ("expediente", "ver"), ("personas", "ver.todas"), ("anualidades", "gestionar"), ("anualidades", "aprobar")), e.Inst);
        var nada = e.D.Cliente(await e.D.UsuarioPoblacion(e.Inst, "nada@an-per.test", null), e.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await ver.PostAsJsonAsync($"/personas/{e.Persona}/anualidades", Propia(1, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nada.GetAsync($"/personas/{e.Persona}/periodos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sinAlcance.GetAsync($"/personas/{e.Persona}/periodos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sinAlcance.PostAsJsonAsync($"/personas/{e.Persona}/anualidades", Propia(1, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await propio.PostAsJsonAsync($"/personas/{e.Persona}/anualidades", Propia(1, 1))).StatusCode);
        var id = await Alta(e.Rh, e.Persona, Propia(1, 1));
        Assert.Equal(HttpStatusCode.Conflict, (await propio.PostAsJsonAsync($"/personas/{e.Persona}/anualidades/{id}/aprobar", new { })).StatusCode);
        Assert.Single((await Leer(propio, "/me/periodos")).GetProperty("registros").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await nada.GetAsync("/me/periodos")).StatusCode);

        var otra = await Entorno("an-per2");
        Assert.Equal(HttpStatusCode.NotFound, (await otra.Rh.GetAsync($"/personas/{e.Persona}/periodos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otra.Aprueba.PostAsJsonAsync($"/personas/{otra.Persona}/anualidades/{id}/aprobar", new { })).StatusCode);
    }

    [Fact]
    public async Task El_rol_de_la_aplicacion_solo_ve_su_institucion_y_no_borra()
    {
        var a = await Entorno("an-rls1");
        var b = await Entorno("an-rls2");
        await Alta(a.Rh, a.Persona, Propia(1, 1));
        await Alta(b.Rh, b.Persona, Propia(1, 1));
        await using var con = new NpgsqlConnection(pg.CadenaApp);
        await con.OpenAsync();
        await using (var fijar = new NpgsqlCommand($"SELECT set_config('app.institucion_id', '{a.Inst}', false)", con)) await fijar.ExecuteNonQueryAsync();
        await using (var ver = new NpgsqlCommand("SELECT string_agg(DISTINCT institucion_id::text, ',') FROM reconocimiento_anualidad", con))
            Assert.Equal(a.Inst.ToString(), (string?)await ver.ExecuteScalarAsync());
        await using var borrar = new NpgsqlCommand("DELETE FROM reconocimiento_anualidad", con);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => borrar.ExecuteNonQueryAsync())).SqlState);
    }
}
