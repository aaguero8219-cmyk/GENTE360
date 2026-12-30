using System.Net;
using System.Net.Http.Json;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 31: un plus se paga por medio de un concepto de planilla y el concepto de carrera profesional queda reservado,
/// para que los mismos puntos no se paguen dos veces. La reserva se prueba tambien directo en la base de datos.
/// </summary>
public class PlusConceptoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record VinculadoDto(long Id, string Codigo, string Nombre, bool Vigente);
    private sealed record PlusDto(long Id, string Codigo, VinculadoDto? Concepto, string EstadoPago, List<object> Columnas);
    private sealed record VersionDto(long Id);
    private sealed record ConceptoDto(long Id, string Codigo, string Origen, List<VersionDto> Versiones);
    private sealed record PendienteDto(string Codigo, string Mensaje, string? Referencia);

    private static string Codigo(string prefijo) => (prefijo + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private static Dictionary<string, object?> Alta(string codigo, string? origen = null, string naturaleza = "Pago", string desde = "2020-01-01")
    {
        var c = new Dictionary<string, object?>
        {
            ["codigo"] = codigo, ["nombre"] = "Concepto " + codigo, ["naturaleza"] = naturaleza,
            ["cotiza"] = true, ["gravaRenta"] = true, ["sumaAguinaldo"] = true, ["sumaSalarioEscolar"] = true,
            ["permiteSalarioGlobal"] = false, ["tipoCalculo"] = "CantidadPorValor", ["orden"] = 20, ["norma"] = "Norma de prueba", ["vigenteDesde"] = desde,
        };
        if (origen is not null) c["origen"] = origen;
        if (naturaleza == "Rebajo") c["claseRebajo"] = "Voluntario";
        return c;
    }

    private async Task<(DatosTenant D, long Inst, HttpClient Cfg, HttpClient Rev, HttpClient Ver)> Escenario(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
        var cfg = await d.UsuarioPlanilla(inst, $"cfg@{codigo}.test", "ver", "configurar");
        var rev = await d.UsuarioPlanilla(inst, $"rev@{codigo}.test", "ver", "revisar");
        var ver = await d.UsuarioPlanilla(inst, $"ver@{codigo}.test", "ver");
        return (d, inst, d.Cliente(cfg, inst), d.Cliente(rev, inst), d.Cliente(ver, inst));
    }

    private static async Task<ConceptoDto> Concepto(HttpClient c, Dictionary<string, object?> cuerpo)
    {
        var r = await c.PostAsJsonAsync("/planillas/conceptos", cuerpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<ConceptoDto>())!;
    }

    private static async Task Aprobar(HttpClient rev, ConceptoDto c) =>
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync($"/planillas/conceptos/versiones/{c.Versiones[0].Id}/aprobar", null)).StatusCode);

    private static async Task<PlusDto> Plus(HttpClient c, string tipo = "Anios")
    {
        var r = await c.PostAsJsonAsync("/planillas/pluses", new { codigo = Codigo("PL"), descripcion = "Plus de prueba", tipo });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<PlusDto>())!;
    }

    private static Task<HttpResponseMessage> Vincular(HttpClient c, long plus, long? concepto) =>
        c.PutAsJsonAsync($"/planillas/pluses/{plus}/concepto", new { conceptoId = concepto });

    private static async Task<PlusDto> Leer(HttpClient c, long plus) => (await c.GetFromJsonAsync<PlusDto>($"/planillas/pluses/{plus}"))!;

    private static async Task<List<PendienteDto>> Pendientes(HttpClient c, string codigoPlus) =>
        (await c.GetFromJsonAsync<List<PendienteDto>>("/planillas/configuracion/pendientes"))!.Where(x => x.Referencia == codigoPlus).ToList();

    private async Task<NpgsqlConnection> ConexionApp(long institucion)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", institucion.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    private async Task<string?> EnBd(long inst, string sql, params (string, object)[] valores)
    {
        await using var cn = await ConexionApp(inst);
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (k, v) in valores) cmd.Parameters.AddWithValue(k, v);
        try { await cmd.ExecuteNonQueryAsync(); return null; }
        catch (PostgresException ex) { return ex.SqlState; }
    }

    [Fact]
    public async Task Un_plus_pasa_de_sin_concepto_a_listo_cuando_se_aprueba_su_concepto()
    {
        var (_, _, cfg, rev, _) = await Escenario("pc-flujo");
        var plus = await Plus(cfg);
        Assert.Equal((null, "SinConcepto"), (plus.Concepto, plus.EstadoPago));
        Assert.Equal("plus_sin_concepto", Assert.Single(await Pendientes(cfg, plus.Codigo)).Codigo);

        var concepto = await Concepto(cfg, Alta(Codigo("ANU")));
        var r = await Vincular(cfg, plus.Id, concepto.Id);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var leido = await Leer(cfg, plus.Id);
        Assert.Equal((concepto.Id, false, "ConceptoNoVigente"), (leido.Concepto!.Id, leido.Concepto.Vigente, leido.EstadoPago));
        Assert.Equal("plus_concepto_no_vigente", Assert.Single(await Pendientes(cfg, plus.Codigo)).Codigo);

        await Aprobar(rev, concepto);
        leido = await Leer(cfg, plus.Id);
        Assert.Equal((true, "Listo"), (leido.Concepto!.Vigente, leido.EstadoPago));
        Assert.Empty(await Pendientes(cfg, plus.Codigo));
        Assert.Equal("Listo", (await cfg.GetFromJsonAsync<List<PlusDto>>("/planillas/pluses"))!.Single(x => x.Id == plus.Id).EstadoPago);
    }

    [Fact]
    public async Task Concepto_aprobado_que_aun_no_rige_no_deja_listo_el_plus()
    {
        var (_, _, cfg, rev, _) = await Escenario("pc-futuro");
        var plus = await Plus(cfg);
        var concepto = await Concepto(cfg, Alta(Codigo("FUT"), desde: "2090-01-01"));
        await Aprobar(rev, concepto);
        Assert.Equal(HttpStatusCode.OK, (await Vincular(cfg, plus.Id, concepto.Id)).StatusCode);
        Assert.Equal("ConceptoNoVigente", (await Leer(cfg, plus.Id)).EstadoPago);
    }

    [Fact]
    public async Task El_concepto_de_carrera_no_se_puede_vincular_ni_por_api_ni_en_la_bd()
    {
        var (_, inst, cfg, rev, _) = await Escenario("pc-carrera");
        var carrera = await Concepto(cfg, Alta(Codigo("CAR"), "CarreraProfesional"));
        Assert.Equal("CarreraProfesional", carrera.Origen);
        await Aprobar(rev, carrera);
        var plus = await Plus(cfg, "Puntos");

        var r = await Vincular(cfg, plus.Id, carrera.Id);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("conceptoId", await r.Content.ReadAsStringAsync());

        const string sql = "UPDATE planilla.plus_salarial SET concepto_id = @c WHERE id = @p";
        Assert.Equal("23503", await EnBd(inst, sql, ("c", carrera.Id), ("p", plus.Id)));
        Assert.Equal("SinConcepto", (await Leer(cfg, plus.Id)).EstadoPago);

        // Control: el mismo UPDATE con un concepto general si entra.
        var general = await Concepto(cfg, Alta(Codigo("GEN")));
        Assert.Null(await EnBd(inst, sql, ("c", general.Id), ("p", plus.Id)));
    }

    [Fact]
    public async Task El_origen_no_cambia_tras_el_alta()
    {
        var (_, inst, cfg, _, _) = await Escenario("pc-origen");
        var general = await Concepto(cfg, Alta(Codigo("OG")));
        var plus = await Plus(cfg);
        Assert.Equal(HttpStatusCode.OK, (await Vincular(cfg, plus.Id, general.Id)).StatusCode);
        Assert.Equal("General", general.Origen);
        Assert.Equal("23514", await EnBd(inst, "UPDATE planilla.concepto SET origen = 'CarreraProfesional' WHERE id = @c", ("c", general.Id)));
    }

    [Fact]
    public async Task Solo_hay_un_concepto_de_carrera_por_institucion()
    {
        var (_, inst, cfg, _, _) = await Escenario("pc-uno-a");
        var (_, _, otra, _, _) = await Escenario("pc-uno-b");
        await Concepto(cfg, Alta(Codigo("C1"), "CarreraProfesional"));
        var r = await cfg.PostAsJsonAsync("/planillas/conceptos", Alta(Codigo("C2"), "CarreraProfesional"));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("carrera", await r.Content.ReadAsStringAsync());
        Assert.Equal("23505", await EnBd(inst,
            "INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, origen, creado_por, creado_en) VALUES (@i, @c, 'x', 'Pago', 'CarreraProfesional', 1, now())",
            ("i", inst), ("c", Codigo("C3"))));
        await Concepto(otra, Alta(Codigo("C1"), "CarreraProfesional"));
    }

    [Fact]
    public async Task Los_conceptos_de_salario_son_unicos_y_no_se_vinculan_a_un_plus()
    {
        var (_, inst, cfg, _, _) = await Escenario("pc-salario");
        var plus = await Plus(cfg);
        foreach (var origen in new[] { "SalarioBase", "SalarioGlobal" })
        {
            var c = await Concepto(cfg, Alta(Codigo("SB"), origen));
            Assert.Equal(HttpStatusCode.Conflict, (await cfg.PostAsJsonAsync("/planillas/conceptos", Alta(Codigo("SB"), origen))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Vincular(cfg, plus.Id, c.Id)).StatusCode);
            Assert.Equal("23503", await EnBd(inst, "UPDATE planilla.plus_salarial SET concepto_id = @c WHERE id = @p", ("c", c.Id), ("p", plus.Id)));
            Assert.Equal(HttpStatusCode.BadRequest, (await cfg.PostAsJsonAsync("/planillas/conceptos", Alta(Codigo("SR"), origen, "Rebajo"))).StatusCode);
        }
        await Concepto(cfg, Alta(Codigo("CA"), "CarreraProfesional"));
    }

    [Fact]
    public async Task Origen_invalido_o_carrera_que_no_es_pago_da_400()
    {
        var (_, _, cfg, _, _) = await Escenario("pc-inval");
        foreach (var malo in new[] { Alta(Codigo("X"), "Otro"), Alta(Codigo("X"), "carreraprofesional"), Alta(Codigo("X"), "CarreraProfesional", "Rebajo") })
        {
            var r = await cfg.PostAsJsonAsync("/planillas/conceptos", malo);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains("origen", await r.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Rebajo_carga_patronal_ajeno_inexistente_o_nulo_dan_400()
    {
        var (_, inst, cfg, _, _) = await Escenario("pc-malos-a");
        var (_, _, otra, _, _) = await Escenario("pc-malos-b");
        var plus = await Plus(cfg);
        var rebajo = await Concepto(cfg, Alta(Codigo("RB"), naturaleza: "Rebajo"));
        var carga = await Concepto(cfg, Alta(Codigo("CP"), naturaleza: "CargaPatronal"));
        var ajeno = await Concepto(otra, Alta(Codigo("AJ")));
        foreach (long? id in new long?[] { rebajo.Id, carga.Id, ajeno.Id, 999999999, null })
            Assert.Equal(HttpStatusCode.BadRequest, (await Vincular(cfg, plus.Id, id)).StatusCode);
        foreach (var id in new[] { rebajo.Id, carga.Id, ajeno.Id })
            Assert.Equal("23503", await EnBd(inst, "UPDATE planilla.plus_salarial SET concepto_id = @c WHERE id = @p", ("c", id), ("p", plus.Id)));
        Assert.Null((await Leer(cfg, plus.Id)).Concepto);
    }

    [Fact]
    public async Task Vincular_exige_configurar_y_un_plus_propio()
    {
        var (_, _, cfg, rev, ver) = await Escenario("pc-perm-a");
        var (_, _, otra, _, _) = await Escenario("pc-perm-b");
        var plus = await Plus(cfg);
        var concepto = await Concepto(cfg, Alta(Codigo("PM")));
        foreach (var sinPermiso in new[] { ver, rev })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Vincular(sinPermiso, plus.Id, concepto.Id)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.DeleteAsync($"/planillas/pluses/{plus.Id}/concepto")).StatusCode);
        }
        var suyo = await Concepto(otra, Alta(Codigo("PM")));
        Assert.Equal(HttpStatusCode.NotFound, (await Vincular(otra, plus.Id, suyo.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otra.DeleteAsync($"/planillas/pluses/{plus.Id}/concepto")).StatusCode);
    }

    [Fact]
    public async Task Editar_y_guardar_la_estructura_conservan_el_concepto_y_quitarlo_queda_en_bitacora()
    {
        var (d, inst, cfg, _, _) = await Escenario("pc-bit");
        var plus = await Plus(cfg);
        var concepto = await Concepto(cfg, Alta(Codigo("BT")));
        Assert.Equal(HttpStatusCode.OK, (await Vincular(cfg, plus.Id, concepto.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Vincular(cfg, plus.Id, concepto.Id)).StatusCode); // repetir no duplica la bitacora

        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync($"/planillas/pluses/{plus.Id}", new { descripcion = "Otra", tipo = "Cantidad" })).StatusCode);
        var est = await cfg.PutAsJsonAsync($"/planillas/pluses/{plus.Id}/estructura", new { columnas = new[] { new { nombre = "A", tipoDato = "Texto" } } });
        Assert.Equal(concepto.Id, (await est.Content.ReadFromJsonAsync<PlusDto>())!.Concepto!.Id);

        var quitar = await cfg.DeleteAsync($"/planillas/pluses/{plus.Id}/concepto");
        Assert.Equal(HttpStatusCode.OK, quitar.StatusCode);
        var final = (await quitar.Content.ReadFromJsonAsync<PlusDto>())!;
        Assert.Equal((null, "SinConcepto", 1), (final.Concepto, final.EstadoPago, final.Columnas.Count));

        await using var db = d.Admin();
        var acciones = await db.Bitacora.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Entidad == "plus_salarial" && x.EntidadId == plus.Id.ToString() && x.Accion.StartsWith("plus_concepto"))
            .OrderBy(x => x.Id).Select(x => x.Accion).ToListAsync();
        Assert.Equal(new[] { "plus_concepto_vinculado", "plus_concepto_desvinculado" }, acciones);
    }

    [Fact]
    public async Task Un_plus_inactivo_no_aparece_en_pendientes()
    {
        var (_, _, cfg, _, _) = await Escenario("pc-inact");
        var plus = await Plus(cfg);
        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync($"/planillas/pluses/{plus.Id}", new { descripcion = "X", tipo = "Anios", activo = false })).StatusCode);
        Assert.Empty(await Pendientes(cfg, plus.Codigo));
    }
}
