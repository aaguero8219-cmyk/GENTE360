using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Infraestructura.Carrera;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 2: valor del punto versionado (ValorPuntoCarrera).</summary>
public class ValorPuntoCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Ruta = "/carrera/valor-punto";

    private async Task<(HttpClient c, long inst, DatosTenant d)> Configurador(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await d.Usuario(inst, $"c@{codigo}.test", permisos: ("carrera", "configurar"));
        return (d.Cliente(u, inst), inst, d);
    }

    [Fact]
    public async Task ValorPunto_nuevo_cierra_anterior_el_dia_previo()
    {
        var (c, inst, d) = await Configurador("vp-cierra");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(Ruta, new { monto = 1000m, resolucion = "R-1", vigenteDesde = "2024-01-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(Ruta, new { monto = 1200m, resolucion = "R-2", vigenteDesde = "2025-03-01" })).StatusCode);

        await using var db = d.Admin();
        var filas = await db.ValoresPuntoCarrera.Where(x => x.InstitucionId == inst).OrderBy(x => x.VigenteDesde).ToListAsync();
        Assert.Equal(2, filas.Count);
        Assert.Equal(new DateOnly(2025, 2, 28), filas[0].VigenteHasta);
        Assert.Null(filas[1].VigenteHasta);

        // Accesor con el rol de la app y el tenant fijado (RLS real).
        await using var cn = new Npgsql.NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using (var set = new Npgsql.NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
        { set.Parameters.AddWithValue("i", inst.ToString()); await set.ExecuteScalarAsync(); }
        await using var dbApp = new Gente360.Infraestructura.Persistencia.Gente360DbContext(
            new DbContextOptionsBuilder<Gente360.Infraestructura.Persistencia.Gente360DbContext>().UseNpgsql(cn).Options);
        var repo = new ReglasCarreraRepositorio(dbApp);
        Assert.Equal(1000m, (await repo.ValorPuntoVigenteAsync(new DateOnly(2025, 2, 28), default))!.Monto);
        Assert.Equal(1200m, (await repo.ValorPuntoVigenteAsync(new DateOnly(2025, 3, 1), default))!.Monto);
        Assert.Null(await repo.ValorPuntoVigenteAsync(new DateOnly(2023, 12, 31), default));
    }

    [Fact]
    public async Task ValorPunto_valida_y_no_admite_inicio_anterior_al_vigente()
    {
        var (c, _, _) = await Configurador("vp-val");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PostAsJsonAsync(Ruta, new { monto = 0m, resolucion = "R", vigenteDesde = "2024-01-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PostAsJsonAsync(Ruta, new { monto = 5m, resolucion = " ", vigenteDesde = "2024-01-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PostAsJsonAsync(Ruta, new { monto = 5m, resolucion = "R" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(Ruta, new { monto = 5m, resolucion = "R", vigenteDesde = "2024-06-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(Ruta, new { monto = 6m, resolucion = "R", vigenteDesde = "2024-01-01" })).StatusCode);
    }

    [Fact]
    public async Task ValorPunto_aislado_por_institucion_y_rls_a_nivel_de_tabla()
    {
        var (ca, a, _) = await Configurador("vp-rls-a");
        var (cb, b, _) = await Configurador("vp-rls-b");
        Assert.Equal(HttpStatusCode.Created, (await ca.PostAsJsonAsync(Ruta, new { monto = 10m, resolucion = "R", vigenteDesde = "2024-01-01" })).StatusCode);
        Assert.Empty((await cb.GetFromJsonAsync<JsonElement>(Ruta)).EnumerateArray());
        Assert.Equal(HttpStatusCode.Created, (await cb.PostAsJsonAsync(Ruta, new { monto = 20m, resolucion = "R", vigenteDesde = "2024-01-01" })).StatusCode);

        foreach (var inst in new[] { a, b })
        {
            await using var cn = new Npgsql.NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new Npgsql.NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
            { set.Parameters.AddWithValue("i", inst.ToString()); await set.ExecuteScalarAsync(); }
            await using var cmd = new Npgsql.NpgsqlCommand("SELECT count(*)::int FROM valor_punto_carrera", cn);
            Assert.Equal(1, (int)(await cmd.ExecuteScalarAsync())!);
        }
        await using var cn2 = new Npgsql.NpgsqlConnection(pg.CadenaApp);
        await cn2.OpenAsync();
        await using var pol = new Npgsql.NpgsqlCommand("SELECT count(*)::int FROM pg_policies WHERE tablename='valor_punto_carrera' AND policyname='aislamiento_institucion'", cn2);
        Assert.Equal(1, (int)(await pol.ExecuteScalarAsync())!);
    }
}
