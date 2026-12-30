using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.Motor;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 35 Task 7: corridas de precalculo. Lanzar (planilla.calcular), procesar en segundo plano persona por persona (una transaccion por
/// persona, reanudable), recalcular sustituyendo la anterior sin tocarla, resultados con totales y alertas, detalle con diferencia contra la
/// corrida anterior y bitacora sin montos. Aislamiento: otra institucion 404 y administrador sin permiso reservado 403 y sin montos.
/// </summary>
public class CorridasTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly SemillaCorridas _c = new(pg);

    // Salario de 800.000, cargas de la persona 10,83 % = 86.640, renta 0 (bajo el primer tramo): neto 713.360.
    private const string Bruto = "800000.00";
    private const string Neto = "713360.00";

    internal static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        var t = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode} {t}");
        return t.Length == 0 ? default : JsonDocument.Parse(t).RootElement.Clone();
    }

    private static HttpClient Calcula(SemillaInsumos.Entorno e) => e.D.Cliente(e.Calc, e.Inst);

    private static async Task<long> Lanzar(HttpClient c, long periodo) =>
        (await Json(await c.PostAsJsonAsync("/planillas/corridas", new { periodoId = periodo }), HttpStatusCode.Accepted)).GetProperty("id").GetInt64();

    /// <summary>Procesa todo lo pendiente de la institucion (como el worker: mientras devuelva true).</summary>
    private async Task<int> Procesar(long inst)
    {
        await using var fabrica = new FabricaApi(pg.CadenaApp);
        var p = fabrica.Services.GetRequiredService<ProcesadorCorrida>();
        var n = 0;
        while (await p.ProcesarSiguienteAsync(inst, default)) n++;
        return n;
    }

    private static async Task<JsonElement> Corrida(HttpClient c, long periodo, long id) =>
        (await Json(await c.GetAsync($"/planillas/corridas?periodoId={periodo}"))).EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == id);

    private static async Task<JsonElement> Resultados(HttpClient c, long corrida, string? alerta = null) =>
        await Json(await c.GetAsync($"/planillas/corridas/{corrida}/resultados" + (alerta is null ? "" : $"?alerta={alerta}")));

    [Fact]
    public async Task Lanzar_y_procesar()
    {
        var (e, ps, periodo) = await _c.Mundo("cor-ok", 3);
        var id = await Lanzar(Calcula(e), periodo);
        Assert.Equal("Pendiente", (await Corrida(e.CVer, periodo, id)).GetProperty("estado").GetString());

        // El procesador global (el que usa el worker) toma la corrida de esta institucion.
        await using (var fabrica = new FabricaApi(pg.CadenaApp))
        {
            var p = fabrica.Services.GetRequiredService<ProcesadorCorrida>();
            while (await p.ProcesarSiguienteAsync(default)) { }
        }

        var c = await Corrida(e.CVer, periodo, id);
        Assert.Equal("Terminada", c.GetProperty("estado").GetString());
        Assert.Equal(3, c.GetProperty("listas").GetInt32());
        Assert.Equal(3, c.GetProperty("total").GetInt32());
        Assert.Equal("35.1", c.GetProperty("versionMotor").GetString());

        var r = await Resultados(e.CVer, id);
        var filas = r.GetProperty("resultados").EnumerateArray().ToList();
        Assert.Equal(3, filas.Count);
        Assert.Equal(ps.Select(p => p.Id).Order(), filas.Select(f => f.GetProperty("personaId").GetInt64()).Order());
        Assert.All(filas, f =>
        {
            Assert.False(f.GetProperty("conError").GetBoolean());
            Assert.Equal(Bruto, f.GetProperty("bruto").GetString());
            Assert.Equal(Neto, f.GetProperty("neto").GetString());
        });

        // Los totales coinciden con el motor puro sobre los mismos insumos y parametros.
        await using var f2 = new FabricaApi(pg.CadenaApp);
        using var scope = f2.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(e.Inst);
        var db = scope.ServiceProvider.GetRequiredService<PlanillasDbContext>();
        var per = await db.Periodos.AsNoTracking().SingleAsync(x => x.Id == periodo);
        var parametros = await scope.ServiceProvider.GetRequiredService<LectorParametrosPeriodo>().LeerAsync(e.Inst, per, default);
        var insumos = await scope.ServiceProvider.GetRequiredService<ArmadorInsumosPersona>().ArmarAsync(e.Inst, per, default);
        var calculos = insumos.Select(x => MotorPlanilla.Calcular(x.Insumos, parametros, PeriodoCalculo.De(per))).ToList();
        var t = r.GetProperty("totales");
        Assert.Equal(3, t.GetProperty("personas").GetInt32());
        Assert.Equal(calculos.Sum(x => x.Bruto).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), t.GetProperty("bruto").GetString());
        Assert.Equal(calculos.Sum(x => x.Neto).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), t.GetProperty("neto").GetString());
        Assert.Equal(calculos.Sum(x => x.CargasPatronales).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), t.GetProperty("cargasPatronales").GetString());
        Assert.Equal("2140080.00", t.GetProperty("neto").GetString());
    }

    [Fact]
    public async Task Persona_con_error_no_detiene()
    {
        var (e, ps, periodo) = await _c.Mundo("cor-err", 3, 1);
        var id = await Lanzar(Calcula(e), periodo);
        Assert.Equal(1, await Procesar(e.Inst));

        var c = await Corrida(e.CVer, periodo, id);
        Assert.Equal("Terminada", c.GetProperty("estado").GetString());
        Assert.Equal(3, c.GetProperty("listas").GetInt32());

        var r = await Resultados(e.CVer, id);
        var filas = r.GetProperty("resultados").EnumerateArray().ToList();
        var mal = Assert.Single(filas, f => f.GetProperty("conError").GetBoolean());
        Assert.Equal(ps[1].Id, mal.GetProperty("personaId").GetInt64());
        Assert.Equal("sin_escala", mal.GetProperty("codigoError").GetString());
        Assert.Equal(2, filas.Count(f => !f.GetProperty("conError").GetBoolean() && f.GetProperty("neto").GetString() == Neto));
        Assert.Equal(1, r.GetProperty("totales").GetProperty("conError").GetInt32());
    }

    [Fact]
    public async Task Recalcular_sustituye()
    {
        var (e, ps, periodo) = await _c.Mundo("cor-recalc", 1);
        var calc = Calcula(e);
        var primera = await Lanzar(calc, periodo);
        await Procesar(e.Inst);
        var r1 = (await Resultados(e.CVer, primera)).GetProperty("resultados")[0].GetProperty("id").GetInt64();
        async Task<(string Huella, string Insumos)> Copia(long rid)
        {
            await using var cn = new Npgsql.NpgsqlConnection(pg.CadenaAdmin);
            await cn.OpenAsync();
            await using var q = new Npgsql.NpgsqlCommand("SELECT huella, insumos::text FROM planilla.resultado_persona WHERE id = @id", cn);
            q.Parameters.AddWithValue("id", rid);
            await using var rd = await q.ExecuteReaderAsync();
            await rd.ReadAsync();
            return (rd.GetString(0), rd.GetString(1));
        }
        var antes = await Copia(r1);
        Assert.Matches("^[0-9a-f]{64}$", antes.Huella);

        // Una rebaja voluntaria nueva, aprobada por otra persona.
        var asoc = await _c.Concepto(e, "ASOC_" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), "Voluntario");
        await _c.S.Ejecutar(@"INSERT INTO planilla.rebajo_persona
            (institucion_id, persona_id, respaldo, vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en, concepto_id, forma, monto,
             beneficiario_nombre, beneficiario_identificacion, referencia, recibido_en)
            VALUES (@i, @p, 'oficio', '2027-01-01', 'Aprobado', @u, now(), @r, now(), @c, 'MontoFijo', 30000, 'Asociacion', '3-101-000000', NULL, '2027-01-01')",
            ("i", e.Inst), ("p", ps[0].Id), ("u", e.Calc), ("r", e.Rev), ("c", asoc));

        // Recalcular: la terminada convive con la nueva hasta que esta termina.
        var segunda = await Lanzar(calc, periodo);
        Assert.Equal("Terminada", (await Corrida(e.CVer, periodo, primera)).GetProperty("estado").GetString());
        await Procesar(e.Inst);
        Assert.Equal("Sustituida", (await Corrida(e.CVer, periodo, primera)).GetProperty("estado").GetString());
        Assert.Equal("Terminada", (await Corrida(e.CVer, periodo, segunda)).GetProperty("estado").GetString());

        var fila = (await Resultados(e.CVer, segunda)).GetProperty("resultados")[0];
        Assert.Equal("30000.00", fila.GetProperty("otrasRebajas").GetString());
        Assert.Equal("683360.00", fila.GetProperty("neto").GetString());

        var d = await Json(await e.CVer.GetAsync($"/planillas/resultados/{fila.GetProperty("id").GetInt64()}"));
        Assert.Equal(primera, d.GetProperty("corridaAnteriorId").GetInt64());
        var grupos = d.GetProperty("grupos").EnumerateArray().ToDictionary(g => g.GetProperty("clase").GetString()!);
        var rebajo = Assert.Single(grupos["Rebajo"].GetProperty("lineas").EnumerateArray());
        Assert.Equal("30000.00", rebajo.GetProperty("monto").GetString());
        Assert.Equal("30000.00", rebajo.GetProperty("diferencia").GetString());
        Assert.All(grupos["Pago"].GetProperty("lineas").EnumerateArray(), l => Assert.Equal("0.00", l.GetProperty("diferencia").GetString()));
        Assert.Equal(new[] { "Pago", "CargaPersona", "Renta", "Rebajo", "CargaPatronal" }, d.GetProperty("grupos").EnumerateArray().Select(g => g.GetProperty("clase").GetString()));

        // La primera conserva su huella y sus insumos.
        Assert.Equal(antes, await Copia(r1));
        var dPrimera = await Json(await e.CVer.GetAsync($"/planillas/resultados/{r1}"));
        Assert.Equal("Sustituida", dPrimera.GetProperty("estadoCorrida").GetString());
        Assert.Equal(Neto, dPrimera.GetProperty("neto").GetString());
    }

    [Fact]
    public async Task Reanuda()
    {
        var (e, ps, periodo) = await _c.Mundo("cor-reanuda", 3);
        var id = await Lanzar(Calcula(e), periodo);
        // Simula una caida: la corrida quedo EnProceso con la primera persona ya guardada.
        var marca = new string('e', 64);
        await _c.S.Ejecutar("UPDATE planilla.corrida SET estado = 'EnProceso', total = 3, listas = 1, iniciada_en = now() WHERE id = @id", ("id", id));
        await _c.S.Ejecutar(@"INSERT INTO planilla.resultado_persona (institucion_id, corrida_id, persona_id, nombramiento_ids, insumos, huella, bruto, cargas_persona,
                renta, otras_rebajas, neto, cargas_patronales, con_error, requiere_revision)
            VALUES (@i, @c, @p, @n, '{}', @h, 1, 0, 0, 0, 1, 0, false, false)", ("i", e.Inst), ("c", id), ("p", ps[0].Id), ("n", ps[0].NombramientoId.ToString()), ("h", marca));

        Assert.Equal(1, await Procesar(e.Inst));

        var c = await Corrida(e.CVer, periodo, id);
        Assert.Equal("Terminada", c.GetProperty("estado").GetString());
        Assert.Equal(3, c.GetProperty("listas").GetInt32());
        var huellas = await _c.S.Escalar<long>("SELECT count(*) FROM planilla.resultado_persona WHERE corrida_id = @c", ("c", id));
        Assert.Equal(3, huellas);
        // La ya guardada no se recalculo.
        Assert.Equal(marca, await _c.S.Escalar<string>("SELECT huella FROM planilla.resultado_persona WHERE corrida_id = @c AND persona_id = @p", ("c", id), ("p", ps[0].Id)));
        Assert.Equal(2, await _c.S.Escalar<long>("SELECT count(*) FROM planilla.resultado_persona WHERE corrida_id = @c AND neto = 713360.00", ("c", id)));
    }

    [Fact]
    public async Task Corrida_en_curso_permisos_y_aislamiento()
    {
        var (e, _, periodo) = await _c.Mundo("cor-perm", 1);
        var calc = Calcula(e);
        var id = await Lanzar(calc, periodo);

        // Otra pendiente o en proceso del mismo periodo: 409.
        var r = await calc.PostAsJsonAsync("/planillas/corridas", new { periodoId = periodo });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("corrida_en_curso", await r.Content.ReadAsStringAsync());

        // Sin planilla.calcular: 403 (ver no lanza ni anula).
        Assert.Equal(HttpStatusCode.Forbidden, (await e.CVer.PostAsJsonAsync("/planillas/corridas", new { periodoId = periodo })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.CVer.PostAsync($"/planillas/corridas/{id}/anular", null)).StatusCode);

        await Procesar(e.Inst);
        var rid = (await Resultados(e.CVer, id)).GetProperty("resultados")[0].GetProperty("id").GetInt64();

        // Otra institucion: 404 en todo.
        var otra = await _c.S.Institucion("cor-perm-otra");
        var calcOtra = otra.D.Cliente(otra.Calc, otra.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await calcOtra.PostAsJsonAsync("/planillas/corridas", new { periodoId = periodo })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await calcOtra.GetAsync($"/planillas/corridas/{id}/resultados")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await calcOtra.GetAsync($"/planillas/resultados/{rid}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await calcOtra.PostAsync($"/planillas/corridas/{id}/anular", null)).StatusCode);
        Assert.Empty((await Json(await calcOtra.GetAsync($"/planillas/corridas?periodoId={periodo}"))).EnumerateArray());

        // Administrador de la institucion sin permiso reservado: 403 y ningun monto.
        var admin = await e.D.Usuario(e.Inst, $"adm@{e.Codigo}.test", true);
        var cAdmin = e.D.Cliente(admin, e.Inst);
        foreach (var ruta in new[] { $"/planillas/corridas/{id}/resultados", $"/planillas/resultados/{rid}", $"/planillas/corridas?periodoId={periodo}" })
        {
            var x = await cAdmin.GetAsync(ruta);
            Assert.Equal(HttpStatusCode.Forbidden, x.StatusCode);
            var cuerpo = await x.Content.ReadAsStringAsync();
            Assert.DoesNotContain("800000", cuerpo);
            Assert.DoesNotContain("713360", cuerpo);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await cAdmin.PostAsJsonAsync("/planillas/corridas", new { periodoId = periodo })).StatusCode);
    }

    [Fact]
    public async Task Periodo_cerrado_y_anular()
    {
        var (e, _, periodo) = await _c.Mundo("cor-anular", 1);
        var calc = Calcula(e);

        // Anular una pendiente libera el periodo; una en proceso no se anula.
        var id = await Lanzar(calc, periodo);
        var a = await Json(await calc.PostAsync($"/planillas/corridas/{id}/anular", null));
        Assert.Equal("Anulada", a.GetProperty("estado").GetString());
        Assert.Equal(e.Calc, a.GetProperty("anuladaPor").GetInt64());
        var id2 = await Lanzar(calc, periodo);
        await _c.S.Ejecutar("UPDATE planilla.corrida SET estado = 'EnProceso' WHERE id = @id", ("id", id2));
        var r = await calc.PostAsync($"/planillas/corridas/{id2}/anular", null);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("corrida_no_anulable", await r.Content.ReadAsStringAsync());
        await Procesar(e.Inst);
        Assert.Equal("Anulada", (await Json(await calc.PostAsync($"/planillas/corridas/{id2}/anular", null))).GetProperty("estado").GetString());

        // Periodo cerrado: 409.
        await _c.S.Ejecutar("UPDATE planilla.periodo_pago SET estado = 'Cerrado' WHERE id = @id", ("id", periodo));
        r = await calc.PostAsJsonAsync("/planillas/corridas", new { periodoId = periodo });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("periodo_cerrado", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Filtro_por_alerta()
    {
        var (e, ps, periodo) = await _c.Mundo("cor-alerta", 1);
        // Sin cuenta aprobada: alerta cuenta_ausente.
        var sinCuenta = await _c.S.Persona(e, new SemillaInsumos.Opciones(ConCuenta: false));
        await _c.Escala(e, sinCuenta.CategoriaId!.Value, 800_000m);
        ps.Add(sinCuenta);
        var id = await Lanzar(Calcula(e), periodo);
        await Procesar(e.Inst);
        var r = await Resultados(e.CVer, id, "cuenta_ausente");
        Assert.Equal(1, r.GetProperty("totalFiltrado").GetInt32());
        var f = Assert.Single(r.GetProperty("resultados").EnumerateArray());
        Assert.Equal(ps[1].Id, f.GetProperty("personaId").GetInt64());
        var alerta = Assert.Single(f.GetProperty("alertas").EnumerateArray());
        Assert.Equal("cuenta_ausente", alerta.GetProperty("codigo").GetString());
        Assert.DoesNotMatch("[0-9]", alerta.GetProperty("mensaje").GetString()!);
        Assert.Equal(2, r.GetProperty("totales").GetProperty("personas").GetInt32());
    }

    [Fact]
    public async Task Detalle_registra_bitacora_sin_montos()
    {
        var (e, ps, periodo) = await _c.Mundo("cor-bit", 1);
        var id = await Lanzar(Calcula(e), periodo);
        await Procesar(e.Inst);
        var rid = (await Resultados(e.CVer, id)).GetProperty("resultados")[0].GetProperty("id").GetInt64();
        var d = await Json(await e.CVer.GetAsync($"/planillas/resultados/{rid}"));
        Assert.Equal(Neto, d.GetProperty("neto").GetString());
        Assert.True(d.GetProperty("corridaAnteriorId").ValueKind == JsonValueKind.Null);

        await using var db = e.D.Admin();
        var entradas = await db.Bitacora.AsNoTracking().Where(b => b.InstitucionId == e.Inst
                && (b.Accion == "resultado_planilla_consultado" || b.Accion == "corrida_solicitada" || b.Accion == "corrida_terminada"))
            .ToListAsync();
        var consulta = Assert.Single(entradas, b => b.Accion == "resultado_planilla_consultado");
        Assert.Equal(e.Ver, consulta.UsuarioId);
        Assert.Equal(rid.ToString(), consulta.EntidadId);
        var det = JsonDocument.Parse(consulta.ValorAnterior!).RootElement;
        Assert.Equal(rid, det.GetProperty("resultadoId").GetInt64());
        Assert.Equal(ps[0].Id, det.GetProperty("personaId").GetInt64());
        Assert.Single(entradas, b => b.Accion == "corrida_solicitada");
        Assert.Single(entradas, b => b.Accion == "corrida_terminada");
        Assert.All(entradas, b =>
        {
            foreach (var v in new[] { b.ValorAnterior ?? "", b.ValorNuevo ?? "" })
            {
                Assert.DoesNotContain("800000", v);
                Assert.DoesNotContain("713360", v);
                Assert.DoesNotContain("86640", v);
            }
        });
    }
}
