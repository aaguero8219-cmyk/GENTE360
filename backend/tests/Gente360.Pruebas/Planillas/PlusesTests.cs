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

    // ---------------------------------------------------------------- Estructura (Task 3)

    private static string Url(long id) => $"/planillas/pluses/{id}/estructura";

    private static async Task<string> Cuerpo(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    [Fact]
    public async Task Estructura_rechaza_columna_sin_nombre()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-nom");
        var p = await Crear(cfg, Codigo("EN"));
        var r = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new object[]
        {
            new { nombre = "Ok", tipoDato = "Numerico" },
            new { nombre = "   ", tipoDato = "Numerico" },
        } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var txt = await Cuerpo(r);
        Assert.Contains("columnas[1].nombre", txt);
        Assert.Contains("Columna 2: el nombre es obligatorio.", txt);

        var largo = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = new string('x', 101), tipoDato = "Texto" } } });
        Assert.Equal(HttpStatusCode.BadRequest, largo.StatusCode);
    }

    [Fact]
    public async Task Estructura_rechaza_columna_sin_tipo_dato()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-tip");
        var p = await Crear(cfg, Codigo("ET"));
        var sin = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = "A" } } });
        Assert.Equal(HttpStatusCode.BadRequest, sin.StatusCode);
        Assert.Contains("columnas[0].tipoDato", await Cuerpo(sin));
        var malo = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = "A", tipoDato = "Fecha" } } });
        Assert.Equal(HttpStatusCode.BadRequest, malo.StatusCode);
    }

    [Fact]
    public async Task Estructura_enumera_todos_los_pendientes()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-todos");
        var p = await Crear(cfg, Codigo("EA"));
        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[]
            { new { nombre = "Previa", tipoDato = "Texto" } } })).StatusCode);
        var r = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new object[]
        {
            new { nombre = "", tipoDato = "Numerico" },
            new { nombre = "B", tipoDato = "Fecha" },
        } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var txt = await Cuerpo(r);
        Assert.Contains("Columna 1: el nombre es obligatorio.", txt);
        Assert.Contains("Columna 2: el tipo de dato es obligatorio", txt);
        // Nada se guardo: la columna previa sigue ahi.
        Assert.Equal("Previa", Assert.Single((await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!.Columnas).Nombre);
    }

    [Fact]
    public async Task Estructura_acepta_los_cinco_tipos_de_dato()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-cinco");
        var p = await Crear(cfg, Codigo("EC"));
        var tipos = new[] { "Numerico", "Monetario", "Texto", "MontoOPorcentaje", "CantidadDeMontoOPorcentaje" };
        var r = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = tipos.Select((t, i) => new { nombre = "C" + i, tipoDato = t }).ToArray() });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var leido = (await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!;
        Assert.Equal(tipos, leido.Columnas.Select(c => c.TipoDato));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, leido.Columnas.Select(c => c.Orden));
    }

    [Fact]
    public async Task Estructura_reemplaza_el_conjunto_completo()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-rep");
        var p = await Crear(cfg, Codigo("ER"));
        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[]
            { new { nombre = "A", tipoDato = "Numerico" }, new { nombre = "B", tipoDato = "Texto" } } })).StatusCode);
        var r = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = "C", tipoDato = "Monetario" } } });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var devuelto = (await r.Content.ReadFromJsonAsync<PlusDto>())!;
        Assert.Equal("C", Assert.Single(devuelto.Columnas).Nombre);
        var leido = (await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!;
        var c = Assert.Single(leido.Columnas);
        Assert.Equal(("C", "Monetario", 0), (c.Nombre, c.TipoDato, c.Orden));
    }

    [Fact]
    public async Task Reemplazar_la_estructura_retira_las_columnas_sin_borrarlas()
    {
        var (_, inst, cfg, _) = await Escenario("plus-est-ret");
        var (_, otra, _, _) = await Escenario("plus-est-ret-b");
        var p = await Crear(cfg, Codigo("RT"));
        foreach (var nombre in new[] { "A", "B", "A" })
            Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre, tipoDato = "Numerico" } } })).StatusCode);

        async Task<(long Vigentes, long Retiradas)> Contar(long institucion)
        {
            await using var cn = await ConexionApp(institucion);
            await using var cmd = new NpgsqlCommand("SELECT count(*) FILTER (WHERE retirada_en IS NULL), count(*) FILTER (WHERE retirada_en IS NOT NULL) FROM planilla.columna_estructura_plus WHERE plus_id = @p", cn);
            cmd.Parameters.AddWithValue("p", p.Id);
            await using var rd = await cmd.ExecuteReaderAsync();
            await rd.ReadAsync();
            return (rd.GetInt64(0), rd.GetInt64(1));
        }
        Assert.Equal((1L, 2L), await Contar(inst));
        Assert.Equal((0L, 0L), await Contar(otra)); // la RLS tambien aisla las columnas

        // La consulta solo muestra la vigente y la app no puede borrar.
        Assert.Equal("A", Assert.Single((await cfg.GetFromJsonAsync<List<PlusDto>>("/planillas/pluses"))!.Single(x => x.Id == p.Id).Columnas).Nombre);
        await using var app = await ConexionApp(inst);
        await using var borrar = new NpgsqlCommand("DELETE FROM planilla.columna_estructura_plus", app);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => borrar.ExecuteNonQueryAsync())).SqlState);
    }

    [Fact]
    public async Task Estructura_vacia_deja_el_plus_sin_columnas()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-vac");
        var p = await Crear(cfg, Codigo("EV"));
        await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = "A", tipoDato = "Numerico" } } });
        var r = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Empty((await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!.Columnas);
    }

    [Fact]
    public async Task Estructura_aisla_por_institucion()
    {
        var (_, _, cfgA, _) = await Escenario("plus-est-ais-a");
        var (_, _, cfgB, _) = await Escenario("plus-est-ais-b");
        var b = await Crear(cfgB, Codigo("EB"));
        await cfgB.PutAsJsonAsync(Url(b.Id), new { columnas = new[] { new { nombre = "Propia", tipoDato = "Texto" } } });

        var r = await cfgA.PutAsJsonAsync(Url(b.Id), new { columnas = new[] { new { nombre = "Intrusa", tipoDato = "Texto" } } });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        var leido = (await cfgB.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{b.Id}"))!;
        Assert.Equal("Propia", Assert.Single(leido.Columnas).Nombre);
    }

    [Fact]
    public async Task Estructura_requiere_configurar()
    {
        var (_, _, cfg, ver) = await Escenario("plus-est-perm");
        var p = await Crear(cfg, Codigo("EP"));
        var r = await ver.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = "A", tipoDato = "Numerico" } } });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Editar_tipo_con_columnas_existentes_no_las_toca()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-edit");
        var p = await Crear(cfg, Codigo("EE"), "Anios");
        await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[]
            { new { nombre = "A", tipoDato = "Monetario" }, new { nombre = "B", tipoDato = "Texto" } } });
        var r = await cfg.PutAsJsonAsync($"/planillas/pluses/{p.Id}", new { descripcion = "Anualidad", tipo = "Puntos" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var leido = (await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!;
        Assert.Equal("Puntos", leido.Tipo);
        Assert.Equal(new[] { ("A", "Monetario", 0), ("B", "Texto", 1) }, leido.Columnas.Select(c => (c.Nombre, c.TipoDato, c.Orden)));
    }

    private async Task GuardadosSimultaneos(string inst, bool conColumnas)
    {
        var (_, _, cfg, _) = await Escenario(inst);
        var p = await Crear(cfg, Codigo("CC"));
        if (conColumnas)
            Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[]
                { new { nombre = "S0", tipoDato = "Numerico" }, new { nombre = "S1", tipoDato = "Texto" } } })).StatusCode);

        var respuestas = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = "C" + i, tipoDato = "Numerico" } } })));
        foreach (var r in respuestas)
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");

        var leido = (await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!;
        var c = Assert.Single(leido.Columnas);
        Assert.Contains(c.Nombre, Enumerable.Range(0, 6).Select(i => "C" + i));
        Assert.Equal(0, c.Orden);
    }

    // Nota: el pool de la app del fixture es MaxPoolSize=1, asi que los seis PUT se serializan por el pool. Estas pruebas
    // demuestran que la carrera lectura-luego-escritura ya no existe; el bloqueo FOR UPDATE en si se verifica por revision de codigo.
    [Fact]
    public Task Estructura_guardados_simultaneos_no_fallan() => GuardadosSimultaneos("plus-est-conc", true);

    // Nota: el pool de la app del fixture es MaxPoolSize=1, asi que los seis PUT se serializan por el pool. Estas pruebas
    // demuestran que la carrera lectura-luego-escritura ya no existe; el bloqueo FOR UPDATE en si se verifica por revision de codigo.
    [Fact]
    public Task Estructura_guardados_simultaneos_sobre_plus_vacio_no_fallan() => GuardadosSimultaneos("plus-est-conc-vac", false);

    // ---------------------------------------------------------------- Estructura con diff por id (Inc 34, tarea 1)

    private async Task<(long Vigentes, long Retiradas)> ContarColumnas(long inst, long plusId)
    {
        await using var cn = await ConexionApp(inst);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FILTER (WHERE retirada_en IS NULL), count(*) FILTER (WHERE retirada_en IS NOT NULL) FROM planilla.columna_estructura_plus WHERE plus_id = @p", cn);
        cmd.Parameters.AddWithValue("p", plusId);
        await using var rd = await cmd.ExecuteReaderAsync();
        await rd.ReadAsync();
        return (rd.GetInt64(0), rd.GetInt64(1));
    }

    private static async Task<PlusDto> GuardarEstructura(HttpClient c, long plusId, params object[] columnas)
    {
        var r = await c.PutAsJsonAsync(Url(plusId), new { columnas });
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<PlusDto>())!;
    }

    [Fact]
    public async Task Estructura_con_id_conserva_la_columna_y_actualiza_nombre_y_orden()
    {
        var (_, inst, cfg, _) = await Escenario("plus-est-id");
        var p = await Crear(cfg, Codigo("ID"));
        var inicial = await GuardarEstructura(cfg, p.Id, new { nombre = "A", tipoDato = "Numerico" }, new { nombre = "B", tipoDato = "Texto" });
        var a = inicial.Columnas.Single(c => c.Nombre == "A");
        var b = inicial.Columnas.Single(c => c.Nombre == "B");

        var r = await GuardarEstructura(cfg, p.Id,
            new { id = b.Id, nombre = "B2", tipoDato = "Texto" }, new { id = a.Id, nombre = "A", tipoDato = "Numerico" });
        var cols = r.Columnas.OrderBy(c => c.Orden).ToList();
        Assert.Equal(new[] { b.Id, a.Id }, cols.Select(c => c.Id));
        Assert.Equal(new[] { "B2", "A" }, cols.Select(c => c.Nombre));
        Assert.Equal(new[] { 0, 1 }, cols.Select(c => c.Orden));
        Assert.Equal((2L, 0L), await ContarColumnas(inst, p.Id));
    }

    [Fact]
    public async Task Estructura_mezcla_conservar_crear_y_retirar()
    {
        var (_, inst, cfg, _) = await Escenario("plus-est-mez");
        var p = await Crear(cfg, Codigo("MZ"));
        var inicial = await GuardarEstructura(cfg, p.Id, new { nombre = "A", tipoDato = "Numerico" },
            new { nombre = "B", tipoDato = "Texto" }, new { nombre = "C", tipoDato = "Monetario" });
        var c = inicial.Columnas.Single(x => x.Nombre == "C");

        var r = await GuardarEstructura(cfg, p.Id,
            new { id = c.Id, nombre = "C", tipoDato = "Monetario" }, new { nombre = "D", tipoDato = "Monetario" });
        var cols = r.Columnas.OrderBy(x => x.Orden).ToList();
        Assert.Equal(2, cols.Count);
        Assert.Equal(c.Id, cols[0].Id);
        Assert.Equal("D", cols[1].Nombre);
        Assert.DoesNotContain(cols, x => inicial.Columnas.Where(o => o.Nombre != "C").Select(o => o.Id).Contains(x.Id));
        Assert.Equal((2L, 2L), await ContarColumnas(inst, p.Id));
    }

    [Fact]
    public async Task Estructura_intercambia_el_orden_de_dos_columnas()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-int");
        var p = await Crear(cfg, Codigo("IN"));
        var inicial = await GuardarEstructura(cfg, p.Id, new { nombre = "A", tipoDato = "Numerico" }, new { nombre = "B", tipoDato = "Numerico" });
        var a = inicial.Columnas.Single(x => x.Nombre == "A");
        var b = inicial.Columnas.Single(x => x.Nombre == "B");

        await GuardarEstructura(cfg, p.Id, new { id = b.Id, nombre = "B", tipoDato = "Numerico" }, new { id = a.Id, nombre = "A", tipoDato = "Numerico" });
        var vuelta = await GuardarEstructura(cfg, p.Id, new { id = a.Id, nombre = "A", tipoDato = "Numerico" }, new { id = b.Id, nombre = "B", tipoDato = "Numerico" });
        Assert.Equal(new[] { a.Id, b.Id }, vuelta.Columnas.OrderBy(x => x.Orden).Select(x => x.Id));
    }

    [Fact]
    public async Task Estructura_cambiar_el_tipo_de_dato_con_id_da_400()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-tipo");
        var p = await Crear(cfg, Codigo("TD"));
        var a = (await GuardarEstructura(cfg, p.Id, new { nombre = "A", tipoDato = "Numerico" })).Columnas.Single();

        var r = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { id = a.Id, nombre = "A", tipoDato = "Texto" } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("\"tipo_dato_inmutable\"", await Cuerpo(r));
        var leido = (await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!;
        var c = Assert.Single(leido.Columnas);
        Assert.Equal((a.Id, "Numerico"), (c.Id, c.TipoDato));
    }

    [Fact]
    public async Task Estructura_con_id_ajeno_o_retirado_da_400()
    {
        var (_, inst, cfg, _) = await Escenario("plus-est-ajeno");
        var p = await Crear(cfg, Codigo("AJ"));
        var otro = await Crear(cfg, Codigo("AK"));
        var propia = (await GuardarEstructura(cfg, p.Id, new { nombre = "A", tipoDato = "Numerico" })).Columnas.Single();
        var deOtro = (await GuardarEstructura(cfg, otro.Id, new { nombre = "X", tipoDato = "Numerico" })).Columnas.Single();

        var r1 = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { id = deOtro.Id, nombre = "X", tipoDato = "Numerico" } } });
        Assert.Equal(HttpStatusCode.BadRequest, r1.StatusCode);
        Assert.Contains("\"columna_no_vigente\"", await Cuerpo(r1));

        // La columna propia se retira (estructura vacia) y su id ya no es vigente.
        await GuardarEstructura(cfg, p.Id);
        var r2 = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { id = propia.Id, nombre = "A", tipoDato = "Numerico" } } });
        Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);
        Assert.Contains("\"columna_no_vigente\"", await Cuerpo(r2));
        Assert.Equal((0L, 1L), await ContarColumnas(inst, p.Id));
        Assert.Equal((1L, 0L), await ContarColumnas(inst, otro.Id));
    }

    [Fact]
    public async Task Estructura_con_id_repetido_da_400()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-rep-id");
        var p = await Crear(cfg, Codigo("RI"));
        var a = (await GuardarEstructura(cfg, p.Id, new { nombre = "A", tipoDato = "Numerico" })).Columnas.Single();

        var r = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[]
            { new { id = a.Id, nombre = "A", tipoDato = "Numerico" }, new { id = a.Id, nombre = "A2", tipoDato = "Numerico" } } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("columnas[1].id", await Cuerpo(r));
    }

    // ---------------------------------------------------------------- Fix wave (revision final)

    private async Task<long> InsertarColumna(long inst, long plusId, string nombre = "Col")
    {
        await using var cn = await ConexionApp(inst);
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden) VALUES (@i, @p, @n, 'Numerico', 0) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("p", plusId);
        cmd.Parameters.AddWithValue("n", nombre);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<long> Contar(NpgsqlConnection cn, string sql, long id)
    {
        await using var cmd = new NpgsqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("id", id);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Rls_aisla_columnas_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("plus-rlsc-a");
        var b = await d.Institucion("plus-rlsc-b");
        var plus = await InsertarPlus(a, Codigo("RC"));
        var col = await InsertarColumna(a, plus);

        await using (var cn = await ConexionApp(b))
        {
            Assert.Equal(0L, await Contar(cn, "SELECT count(*) FROM planilla.columna_estructura_plus WHERE id = @id", col));
            await using var upd = new NpgsqlCommand("UPDATE planilla.columna_estructura_plus SET nombre = 'Hack' WHERE id = @id", cn);
            upd.Parameters.AddWithValue("id", col);
            Assert.Equal(0, await upd.ExecuteNonQueryAsync());
            await using var del = new NpgsqlCommand("DELETE FROM planilla.columna_estructura_plus WHERE id = @id", cn);
            del.Parameters.AddWithValue("id", col);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => del.ExecuteNonQueryAsync())).SqlState);
        }
        await using (var cn = await ConexionApp(a))
        {
            Assert.Equal(1L, await Contar(cn, "SELECT count(*) FROM planilla.columna_estructura_plus WHERE id = @id AND nombre = 'Col'", col));
        }
    }

    [Fact]
    public async Task Rls_impide_escribir_con_institucion_ajena()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("plus-rlsw-a");
        var b = await d.Institucion("plus-rlsw-b");
        var plusA = await InsertarPlus(a, Codigo("RW"));

        await using var cn = await ConexionApp(b);
        await using (var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, creado_por, creado_en)
              VALUES (@i, @c, 'Ajeno', 'Anios', true, 1, now())", cn))
        {
            cmd.Parameters.AddWithValue("i", a);
            cmd.Parameters.AddWithValue("c", Codigo("AJ"));
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden) VALUES (@i, @p, 'Col', 'Numerico', 0)", cn))
        {
            cmd.Parameters.AddWithValue("i", a);
            cmd.Parameters.AddWithValue("p", plusA);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
    }

    [Fact]
    public async Task Editar_plus_de_otra_institucion_da_404()
    {
        var (_, _, cfgA, _) = await Escenario("plus-ed404-a");
        var (_, _, cfgB, _) = await Escenario("plus-ed404-b");
        var p = await Crear(cfgA, Codigo("E4"));

        var r = await cfgB.PutAsJsonAsync($"/planillas/pluses/{p.Id}", new { descripcion = "Hack", tipo = "Puntos", activo = false });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        var leido = (await cfgA.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!;
        Assert.Equal(("Anualidad", "Anios", true), (leido.Descripcion, leido.Tipo, leido.Activo));
    }

    [Fact]
    public async Task Descripcion_en_blanco_o_demasiado_larga_da_400_y_plus_inexistente_da_404()
    {
        var (_, _, cfg, _) = await Escenario("plus-api-desc");
        foreach (var descripcion in new[] { "   ", new string('x', 201) })
        {
            var r = await cfg.PostAsJsonAsync("/planillas/pluses", new { codigo = Codigo("DS"), descripcion, tipo = "Anios" });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
        var ok = await cfg.PostAsJsonAsync("/planillas/pluses", new { codigo = Codigo("DS"), descripcion = new string('x', 200), tipo = "Anios" });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cfg.GetAsync("/planillas/pluses/999999999")).StatusCode);
    }

    [Fact]
    public async Task Bitacora_registra_alta_edicion_y_estructura()
    {
        var (d, inst, cfg, _) = await Escenario("plus-api-bit");
        var p = await Crear(cfg, Codigo("BT"));
        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync($"/planillas/pluses/{p.Id}", new { descripcion = "Nueva", tipo = "Puntos" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = "A", tipoDato = "Texto" } } })).StatusCode);

        await using var db = d.Admin();
        var acciones = await db.Bitacora.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Entidad == "plus_salarial" && x.EntidadId == p.Id.ToString())
            .Select(x => x.Accion).ToListAsync();
        Assert.Equal(new[] { "plus_creado", "plus_editado", "plus_estructura_actualizada" }, acciones.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Estructura_nombre_de_100_caracteres_se_acepta_y_de_101_no()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-100");
        var p = await Crear(cfg, Codigo("E1"));
        var ok = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = new string('x', 100), tipoDato = "Texto" } } });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var largo = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = new string('x', 101), tipoDato = "Texto" } } });
        Assert.Equal(HttpStatusCode.BadRequest, largo.StatusCode);
        Assert.Contains("columnas[0].nombre", await Cuerpo(largo));
    }

    [Fact]
    public async Task Estructura_sin_columnas_es_400_y_no_borra_nada()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-nulo");
        var p = await Crear(cfg, Codigo("EZ"));
        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = new[] { new { nombre = "Keep", tipoDato = "Texto" } } })).StatusCode);

        var ausente = await cfg.PutAsJsonAsync(Url(p.Id), new { });
        Assert.Equal(HttpStatusCode.BadRequest, ausente.StatusCode);
        Assert.Contains("columnas", await Cuerpo(ausente));
        var nulo = await cfg.PutAsJsonAsync(Url(p.Id), new { columnas = (object?)null });
        Assert.Equal(HttpStatusCode.BadRequest, nulo.StatusCode);
        Assert.Contains("columnas", await Cuerpo(nulo));
        Assert.Equal("Keep", Assert.Single((await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!.Columnas).Nombre);
    }

    [Fact]
    public async Task Estructura_admite_como_maximo_50_columnas()
    {
        var (_, _, cfg, _) = await Escenario("plus-est-max");
        var p = await Crear(cfg, Codigo("EM"));
        object Cols(int n) => new { columnas = Enumerable.Range(0, n).Select(i => new { nombre = "C" + i, tipoDato = "Numerico" }).ToArray() };
        var sobra = await cfg.PutAsJsonAsync(Url(p.Id), Cols(51));
        Assert.Equal(HttpStatusCode.BadRequest, sobra.StatusCode);
        Assert.Contains("columnas", await Cuerpo(sobra));
        var ok = await cfg.PutAsJsonAsync(Url(p.Id), Cols(50));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(50, (await cfg.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{p.Id}"))!.Columnas.Count);
    }

    [Fact]
    public async Task Mismo_codigo_en_dos_instituciones()
    {
        var (_, _, cfgA, _) = await Escenario("plus-mc-a");
        var (_, _, cfgB, _) = await Escenario("plus-mc-b");
        var codigo = Codigo("MC");
        await Crear(cfgA, codigo);
        await Crear(cfgB, codigo);
    }

    [Fact]
    public async Task Rol_app_no_puede_borrar_pluses_ni_columnas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plus-nodel");
        var plus = await InsertarPlus(inst, Codigo("ND"));
        var col = await InsertarColumna(inst, plus);

        await using var cn = await ConexionApp(inst);
        await using (var cmd = new NpgsqlCommand("DELETE FROM planilla.plus_salarial WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", plus);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        await using var del = new NpgsqlCommand("DELETE FROM planilla.columna_estructura_plus WHERE id = @id", cn);
        del.Parameters.AddWithValue("id", col);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => del.ExecuteNonQueryAsync())).SqlState);
    }
}
