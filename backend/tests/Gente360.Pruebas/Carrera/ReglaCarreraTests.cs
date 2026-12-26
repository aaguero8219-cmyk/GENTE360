using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Infraestructura.Carrera;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 2: tabla de puntaje versionada (ReglaCarrera).</summary>
public class ReglaCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/carrera/reglas";

    private async Task<(HttpClient c, long inst, DatosTenant d)> Configurador(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await d.Usuario(inst, $"c@{codigo}.test", permisos: ("carrera", "configurar"));
        return (d.Cliente(u, inst), inst, d);
    }

    private static object Regla(string tipo, string desde, string? hasta = null, string? norma = "Reglamento X", decimal? tope = 40m) => new
    {
        regimen = "ServicioCivil", tipoAtestado = tipo, puntosPorUnidad = 1m, horasPorPunto = 40m, maxPuntosPorActividad = 5m,
        topeTotalCapacitacion = tope, aniosVigencia = 5, norma, vigenteDesde = desde, vigenteHasta = hasta
    };

    [Fact]
    public async Task ReglaCarrera_rechaza_vigencias_traslapadas()
    {
        var (c, _, _) = await Configurador("reg-solape");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(Ruta, Regla("Aprovechamiento", "2024-01-01", "2024-12-31"))).StatusCode);
        // Traslapa con la primera.
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Ruta, Regla("Aprovechamiento", "2024-12-31"))).StatusCode);
        // Contigua: ok. Abierta desde 2025.
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(Ruta, Regla("Aprovechamiento", "2025-01-01"))).StatusCode);
        // Otra abierta que traslapa con la abierta.
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Ruta, Regla("Aprovechamiento", "2030-01-01"))).StatusCode);
        // Otro tipo no choca.
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(Ruta, Regla("Participacion", "2024-06-01"))).StatusCode);
    }

    [Fact]
    public async Task ReglaCarrera_put_que_traslapa_da_409()
    {
        var (c, _, _) = await Configurador("reg-put");
        var a = await (await c.PostAsJsonAsync(Ruta, Regla("Licenciatura", "2024-01-01", "2024-12-31"))).Content.ReadFromJsonAsync<JsonElement>();
        await c.PostAsJsonAsync(Ruta, Regla("Licenciatura", "2025-01-01"));
        var id = a.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"{Ruta}/{id}", Regla("Licenciatura", "2024-01-01", "2025-06-30"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"{Ruta}/{id}", Regla("Licenciatura", "2024-01-01", "2024-11-30"))).StatusCode);
    }

    [Fact]
    public async Task ReglaCarrera_exige_norma_y_fecha_inicio()
    {
        var (c, _, _) = await Configurador("reg-422");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PostAsJsonAsync(Ruta, Regla("X", "2024-01-01", norma: null))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PostAsJsonAsync(Ruta, Regla("X", "2024-01-01", norma: "  "))).StatusCode);
        var sinFecha = new { regimen = "ServicioCivil", tipoAtestado = "X", norma = "N", aniosVigencia = 1 };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PostAsJsonAsync(Ruta, sinFecha)).StatusCode);
    }

    [Fact]
    public async Task ReglaCarrera_tope_total_desactivable()
    {
        var (c, inst, d) = await Configurador("reg-tope");
        var r = await c.PostAsJsonAsync(Ruta, Regla("Congreso", "2024-01-01", tope: null));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        await using var db = d.Admin();
        var fila = await db.ReglasCarrera.SingleAsync(x => x.InstitucionId == inst && x.TipoAtestado == "Congreso");
        Assert.Null(fila.TopeTotalCapacitacion);
        Assert.Equal(RegimenCarrera.ServicioCivil, fila.Regimen);
    }

    [Fact]
    public async Task Put_y_post_sin_permiso_da_403_pero_get_lee()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("reg-403");
        var c = d.Cliente(await d.Usuario(inst, "l@reg-403.test"), inst);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync(Ruta, Regla("X", "2024-01-01"))).StatusCode);
    }

    [Fact]
    public async Task VigenteParaAsync_devuelve_la_regla_de_la_fecha()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("reg-vig");
        await using (var db = d.Admin())
        {
            db.ReglasCarrera.AddRange(
                new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "T", PuntosPorUnidad = 1, Norma = "N1", VigenteDesde = new(2020, 1, 1), VigenteHasta = new(2023, 12, 31) },
                new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "T", PuntosPorUnidad = 2, Norma = "N2", VigenteDesde = new(2024, 1, 1) });
            await db.SaveChangesAsync();
        }
        await using var db2 = d.Admin();
        var repo = new ReglasCarreraRepositorio(db2);
        Assert.Equal(1, (await repo.VigenteParaAsync("T", new DateOnly(2022, 5, 1), default))!.PuntosPorUnidad);
        Assert.Equal(2, (await repo.VigenteParaAsync("T", new DateOnly(2030, 5, 1), default))!.PuntosPorUnidad);
        Assert.Null(await repo.VigenteParaAsync("T", new DateOnly(2019, 5, 1), default));
        Assert.Null(await repo.VigenteParaAsync("otro", new DateOnly(2022, 5, 1), default));
    }

    [Fact]
    public async Task VigenteParaAsync_filtra_por_el_regimen_de_la_institucion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("reg-regimen");
        await using (var db = d.Admin())
        {
            // Mismo tipo y vigencia solapada; el regimen "equivocado" tiene el VigenteDesde mas reciente (ganaria el OrderByDescending).
            db.ReglasCarrera.AddRange(
                new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "R", PuntosPorUnidad = 1, Norma = "SC", VigenteDesde = new(2020, 1, 1) },
                new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.AutoridadPresupuestaria, TipoAtestado = "R", PuntosPorUnidad = 9, Norma = "AP", VigenteDesde = new(2022, 1, 1) });
            db.ParametrosCarrera.Add(new ParametrosCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil });
            await db.SaveChangesAsync();
        }
        await using var db2 = d.Admin();
        var repo = new ReglasCarreraRepositorio(db2);
        Assert.Equal(1, (await repo.VigenteParaAsync("R", new DateOnly(2024, 5, 1), default))!.PuntosPorUnidad);
    }

    [Fact]
    public async Task ReglaCarrera_aislada_por_institucion_y_rls_a_nivel_de_tabla()
    {
        var (ca, a, d) = await Configurador("reg-rls-a");
        var (cb, b, _) = await Configurador("reg-rls-b");
        Assert.Equal(HttpStatusCode.Created, (await ca.PostAsJsonAsync(Ruta, Regla("Fuga", "2024-01-01"))).StatusCode);
        // B no la ve y puede crear la misma sin chocar.
        Assert.Empty((await cb.GetFromJsonAsync<JsonElement>(Ruta)).EnumerateArray());
        Assert.Equal(HttpStatusCode.Created, (await cb.PostAsJsonAsync(Ruta, Regla("Fuga", "2024-01-01"))).StatusCode);

        foreach (var inst in new[] { a, b })
        {
            await using var cn = new Npgsql.NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new Npgsql.NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
            { set.Parameters.AddWithValue("i", inst.ToString()); await set.ExecuteScalarAsync(); }
            await using var cmd = new Npgsql.NpgsqlCommand("SELECT count(*)::int FROM regla_carrera", cn);
            Assert.Equal(1, (int)(await cmd.ExecuteScalarAsync())!);
        }
        await using var cn2 = new Npgsql.NpgsqlConnection(pg.CadenaApp);
        await cn2.OpenAsync();
        await using var pol = new Npgsql.NpgsqlCommand("SELECT count(*)::int FROM pg_policies WHERE tablename='regla_carrera' AND policyname='aislamiento_institucion'", cn2);
        Assert.Equal(1, (int)(await pol.ExecuteScalarAsync())!);
    }
}
