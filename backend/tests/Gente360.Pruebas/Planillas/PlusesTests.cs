using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Gente360.Pruebas.Integracion;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 29, pluses salariales: esquema y RLS. Aislamiento por institucion, codigo con formato y con trigger de identidad,
/// y la columna de estructura solo cuelga de un plus de su propia institucion (FK compuesta). Cada prueba usa
/// instituciones y codigos propios.
/// </summary>
public class PlusesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Codigo(string prefijo) => (prefijo + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private async Task<NpgsqlConnection> ConexionApp(long institucion)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", institucion.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    private async Task<long> InsertarPlus(long inst, string codigo)
    {
        await using var cn = await ConexionApp(inst);
        await using var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, creado_por, creado_en)
              VALUES (@i, @c, 'Plus de prueba', 'Anios', true, 1, now()) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("c", codigo);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Rls_aisla_pluses_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("plus-rls-a");
        var b = await d.Institucion("plus-rls-b");
        var codigo = Codigo("RLS");
        var id = await InsertarPlus(a, codigo);

        await using (var cn = await ConexionApp(a))
        await using (var cmd = new NpgsqlCommand("SELECT count(*) FROM planilla.plus_salarial WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", id);
            Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync())!);
        }
        await using (var cn = await ConexionApp(b))
        await using (var cmd = new NpgsqlCommand("SELECT count(*) FROM planilla.plus_salarial WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", id);
            Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
        }
    }

    [Fact]
    public async Task Codigo_invalido_lo_rechaza_la_bd()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plus-cod");
        var ex = await Assert.ThrowsAsync<PostgresException>(() => InsertarPlus(inst, "minuscula"));
        Assert.Equal("23514", ex.SqlState);
    }

    [Fact]
    public async Task Codigo_es_inmutable_tras_el_alta()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plus-inm");
        var id = await InsertarPlus(inst, Codigo("INM"));

        await using var cn = await ConexionApp(inst);
        await using (var cmd = new NpgsqlCommand("UPDATE planilla.plus_salarial SET codigo = @c WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("c", Codigo("OTRO"));
            cmd.Parameters.AddWithValue("id", id);
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        // La descripcion si se puede corregir.
        await using var ok = new NpgsqlCommand("UPDATE planilla.plus_salarial SET descripcion = 'Corregida' WHERE id = @id", cn);
        ok.Parameters.AddWithValue("id", id);
        Assert.Equal(1, await ok.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Columna_cuelga_solo_de_un_plus_de_su_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("plus-fk-a");
        var b = await d.Institucion("plus-fk-b");
        var plusB = await InsertarPlus(b, Codigo("FK"));

        // Columna de la institucion A apuntando a un plus de B: la FK compuesta (plus_id, institucion_id) lo impide.
        await using (var cn = await ConexionApp(a))
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden) VALUES (@i, @p, 'Col', 'Numerico', 0)", cn))
        {
            cmd.Parameters.AddWithValue("i", a);
            cmd.Parameters.AddWithValue("p", plusB);
            Assert.Equal("23503", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        // En su propia institucion si entra.
        await using (var cn = await ConexionApp(b))
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden) VALUES (@i, @p, 'Col', 'Numerico', 0)", cn))
        {
            cmd.Parameters.AddWithValue("i", b);
            cmd.Parameters.AddWithValue("p", plusB);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }
    }

    // ---------------------------------------------------------------- API (Task 2)

    private sealed record ColumnaDto(long Id, string Nombre, string TipoDato, int Orden);
    private sealed record PlusDto(long Id, string Codigo, string Descripcion, string Tipo, bool Activo, List<ColumnaDto> Columnas);

    private async Task<(DatosTenant D, long Inst, HttpClient Cfg, HttpClient Ver)> Escenario(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
        var cfg = await d.UsuarioPlanilla(inst, $"cfg@{codigo}.test", "ver", "configurar");
        var ver = await d.UsuarioPlanilla(inst, $"ver@{codigo}.test", "ver");
        return (d, inst, d.Cliente(cfg, inst), d.Cliente(ver, inst));
    }

    private static async Task<PlusDto> Crear(HttpClient c, string codigo, string tipo = "Anios")
    {
        var r = await c.PostAsJsonAsync("/planillas/pluses", new { codigo, descripcion = "Anualidad", tipo });
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<PlusDto>())!;
    }

    [Fact]
    public async Task Alta_exige_tipo_valido()
    {
        var (_, _, cfg, _) = await Escenario("plus-api-tipo");
        var sin = await cfg.PostAsJsonAsync("/planillas/pluses", new { codigo = Codigo("T"), descripcion = "X" });
        Assert.Equal(HttpStatusCode.BadRequest, sin.StatusCode);
        var malo = await cfg.PostAsJsonAsync("/planillas/pluses", new { codigo = Codigo("T"), descripcion = "X", tipo = "X" });
        Assert.Equal(HttpStatusCode.BadRequest, malo.StatusCode);
    }

    [Fact]
    public async Task Alta_exige_codigo_con_formato()
    {
        var (_, _, cfg, _) = await Escenario("plus-api-cod");
        foreach (var codigo in new[] { "mins", "" })
        {
            var r = await cfg.PostAsJsonAsync("/planillas/pluses", new { codigo, descripcion = "X", tipo = "Anios" });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
    }

    [Fact]
    public async Task Alta_crea_plus_con_tipo()
    {
        var (_, _, cfg, _) = await Escenario("plus-api-alta");
        var codigo = Codigo("ANU");
        var creado = await Crear(cfg, codigo, "Puntos");
        Assert.Equal(codigo, creado.Codigo);
        Assert.Equal("Puntos", creado.Tipo);
        Assert.True(creado.Activo);

        var r = await cfg.GetAsync($"/planillas/pluses/{creado.Id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var leido = (await r.Content.ReadFromJsonAsync<PlusDto>())!;
        Assert.Equal(codigo, leido.Codigo);
        Assert.Empty(leido.Columnas);
    }

    [Fact]
    public async Task Codigo_duplicado_en_la_institucion_da_409()
    {
        var (_, _, cfg, _) = await Escenario("plus-api-dup");
        var codigo = Codigo("DUP");
        await Crear(cfg, codigo);
        var r = await cfg.PostAsJsonAsync("/planillas/pluses", new { codigo, descripcion = "Otro", tipo = "Cantidad" });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Listar_solo_trae_los_de_la_institucion()
    {
        var (_, _, cfgA, _) = await Escenario("plus-api-lis-a");
        var (_, _, cfgB, _) = await Escenario("plus-api-lis-b");
        var a = await Crear(cfgA, Codigo("LA"));
        var b = await Crear(cfgB, Codigo("LB"));

        var deA = (await cfgA.GetFromJsonAsync<List<PlusDto>>("/planillas/pluses"))!;
        Assert.Contains(deA, x => x.Id == a.Id);
        Assert.DoesNotContain(deA, x => x.Id == b.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await cfgA.GetAsync($"/planillas/pluses/{b.Id}")).StatusCode);
    }

    [Fact]
    public async Task Editar_cambia_descripcion_tipo_activo_pero_no_codigo()
    {
        var (_, _, cfg, _) = await Escenario("plus-api-edit");
        var codigo = Codigo("ED");
        var p = await Crear(cfg, codigo);

        var r = await cfg.PutAsJsonAsync($"/planillas/pluses/{p.Id}",
            new { codigo = Codigo("OTRO"), descripcion = "Nueva", tipo = "Cantidad", activo = false });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var leido = (await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!;
        Assert.Equal(codigo, leido.Codigo);
        Assert.Equal("Nueva", leido.Descripcion);
        Assert.Equal("Cantidad", leido.Tipo);
        Assert.False(leido.Activo);

        // Activo ausente conserva el valor actual; tipo ausente es 400.
        var sinActivo = await cfg.PutAsJsonAsync($"/planillas/pluses/{p.Id}", new { descripcion = "Otra", tipo = "Anios" });
        Assert.Equal(HttpStatusCode.OK, sinActivo.StatusCode);
        Assert.False((await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!.Activo);
        var sinTipo = await cfg.PutAsJsonAsync($"/planillas/pluses/{p.Id}", new { descripcion = "Otra" });
        Assert.Equal(HttpStatusCode.BadRequest, sinTipo.StatusCode);
    }

    [Fact]
    public async Task Requiere_configurar_para_alta_y_edicion()
    {
        var (_, _, cfg, ver) = await Escenario("plus-api-perm");
        var p = await Crear(cfg, Codigo("PM"));
        var alta = await ver.PostAsJsonAsync("/planillas/pluses", new { codigo = Codigo("PM"), descripcion = "X", tipo = "Anios" });
        Assert.Equal(HttpStatusCode.Forbidden, alta.StatusCode);
        var edit = await ver.PutAsJsonAsync($"/planillas/pluses/{p.Id}", new { descripcion = "X", tipo = "Anios" });
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ver.GetAsync("/planillas/pluses")).StatusCode);
    }
}
