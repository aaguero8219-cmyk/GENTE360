using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Gente360.Infraestructura.Planillas.Motor;
using Gente360.Pruebas.Integracion;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit.Abstractions;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 35 Task 7, meta de la spec 8.1: 1.000 personas en menos de cinco minutos. Clase y contenedor propios; se siembra en bloque (una
/// persona completa y 999 copias por INSERT ... SELECT generate_series). Se excluye de la corrida normal con el filtro de su categoria.
/// </summary>
[Trait("Categoria", "Rendimiento")]
public class CorridasRendimientoTests(PostgresFixture pg, ITestOutputHelper salida) : IClassFixture<PostgresFixture>
{
    private const int Personas = 1000;

    /// <summary>Copia <paramref name="n"/> veces la fila <paramref name="id"/> de <paramref name="tabla"/> cambiando las columnas indicadas (expresiones en g).</summary>
    private static async Task Clonar(NpgsqlConnection cn, string tabla, long id, int n, Dictionary<string, string> cambios)
    {
        var columnas = new List<string>();
        await using (var q = new NpgsqlCommand(@"SELECT column_name FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name = @t AND column_name <> 'id' AND is_identity = 'NO' AND is_generated = 'NEVER'
                ORDER BY ordinal_position", cn))
        {
            q.Parameters.AddWithValue("t", tabla);
            await using var rd = await q.ExecuteReaderAsync();
            while (await rd.ReadAsync()) columnas.Add(rd.GetString(0));
        }
        var select = string.Join(", ", columnas.Select(c => cambios.TryGetValue(c, out var x) ? x : "t." + c));
        await using var cmd = new NpgsqlCommand(
            $"INSERT INTO public.{tabla} ({string.Join(", ", columnas)}) SELECT {select} FROM public.{tabla} t, generate_series(1, {n}) g WHERE t.id = {id}", cn);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Rendimiento_mil_personas_en_menos_de_cinco_minutos()
    {
        var c = new SemillaCorridas(pg);
        var siembra = Stopwatch.StartNew();
        var (e, ps, periodo) = await c.Mundo("cor-rend", 1);
        var p = ps[0];
        await using (var cn = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await cn.OpenAsync();
            var n = Personas - 1;
            await Clonar(cn, "persona", p.Id, n, new() { ["numero_identificacion"] = "'R-' || g" });
            await Clonar(cn, "plaza", p.PlazaId!.Value, n, new() { ["numero"] = "'PZR-' || g" });
            await Clonar(cn, "nombramiento", p.NombramientoId, n, new()
            {
                ["persona_id"] = $"(SELECT x.id FROM public.persona x WHERE x.institucion_id = {e.Inst} AND x.numero_identificacion = 'R-' || g)",
                ["plaza_id"] = $"(SELECT x.id FROM public.plaza x WHERE x.institucion_id = {e.Inst} AND x.numero = 'PZR-' || g)",
            });
        }
        salida.WriteLine($"Siembra: {siembra.Elapsed.TotalSeconds:0.0} s");

        var calc = e.D.Cliente(e.Calc, e.Inst);
        var r = await calc.PostAsJsonAsync("/planillas/corridas", new { periodoId = periodo });
        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetInt64();

        var reloj = Stopwatch.StartNew();
        await using (var fabrica = new FabricaApi(pg.CadenaApp))
        {
            var procesador = fabrica.Services.GetRequiredService<ProcesadorCorrida>();
            while (await procesador.ProcesarSiguienteAsync(e.Inst, default)) { }
        }
        reloj.Stop();
        salida.WriteLine($"Corrida de {Personas} personas: {reloj.Elapsed.TotalSeconds:0.0} s");

        Assert.Equal("Terminada", await c.S.Escalar<string>("SELECT estado FROM planilla.corrida WHERE id = @id", ("id", id)));
        Assert.Equal(Personas, await c.S.Escalar<int>("SELECT listas FROM planilla.corrida WHERE id = @id", ("id", id)));
        Assert.Equal(0L, await c.S.Escalar<long>("SELECT count(*) FROM planilla.resultado_persona WHERE corrida_id = @id AND con_error", ("id", id)));
        Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(300), $"La corrida tardo {reloj.Elapsed.TotalSeconds:0.0} s");
    }
}
