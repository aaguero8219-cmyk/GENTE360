using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.Motor;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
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
    public async Task Resultados_solo_cambian_mientras_la_corrida_esta_en_proceso()
    {
        var (e, _, periodo) = await _c.Mundo("cor-inmut", 1);
        var id = await Lanzar(Calcula(e), periodo);
        Assert.Equal(1, await Procesar(e.Inst));
        var rp = await _c.S.Escalar<long>("SELECT id FROM planilla.resultado_persona WHERE corrida_id = @c", ("c", id));

        // En proceso (como el worker): se escribe y se actualiza.
        await _c.S.Ejecutar("UPDATE planilla.corrida SET estado = 'EnProceso' WHERE id = @c", ("c", id));
        await _c.S.Ejecutar("UPDATE planilla.resultado_persona SET requiere_revision = requiere_revision WHERE id = @r", ("r", rp));
        await _c.S.Ejecutar("UPDATE planilla.resultado_linea SET explicacion = explicacion WHERE resultado_id = @r", ("r", rp));
        await _c.S.Ejecutar("INSERT INTO planilla.resultado_alerta (institucion_id, resultado_id, codigo, mensaje) VALUES (@i, @r, 'prueba', 'Alerta de prueba')",
            ("i", e.Inst), ("r", rp));
        await _c.S.Ejecutar("UPDATE planilla.resultado_alerta SET mensaje = mensaje WHERE resultado_id = @r", ("r", rp));

        // Terminada o Sustituida (el cambio de estado de la corrida si se permite): los resultados ya no se tocan.
        foreach (var estado in new[] { "Terminada", "Sustituida", "Anulada" })
        {
            if (estado == "Anulada")
                await _c.S.Ejecutar("UPDATE planilla.corrida SET estado = 'Anulada', anulada_por = @u, anulada_en = now() WHERE id = @c", ("c", id), ("u", e.Calc));
            else
                await _c.S.Ejecutar("UPDATE planilla.corrida SET estado = @s WHERE id = @c", ("c", id), ("s", estado));
            foreach (var sql in new[]
            {
                "UPDATE planilla.resultado_persona SET neto = 0 WHERE id = @r",
                "UPDATE planilla.resultado_linea SET monto = 0 WHERE resultado_id = @r",
                "UPDATE planilla.resultado_alerta SET mensaje = 'x' WHERE resultado_id = @r",
            })
            {
                var ex = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => _c.S.Ejecutar(sql, ("r", rp)));
                Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation, ex.SqlState);
            }
        }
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

    // ---------------------------------------------------------------- fix round 1

    /// <summary>Fuente de insumos que siempre falla: armado determinista roto.</summary>
    private sealed class FuenteQueFalla : IFuenteInsumos
    {
        public Task<IReadOnlyList<NombramientoInsumo>> NombramientosVigentesAsync(long inst, DateOnly fecha, CancellationToken ct) =>
            throw new InvalidOperationException("fuente rota");
        public Task<IReadOnlyList<NombramientoInsumo>> NombramientosEnRangoAsync(long inst, DateOnly desde, DateOnly hasta, CancellationToken ct) =>
            throw new InvalidOperationException("fuente rota");
    }

    private async Task<bool> ProcesarRoto(long inst, TimeSpan espera)
    {
        await using var fabrica = new FabricaApi(pg.CadenaApp);
        await using var rota = fabrica.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddScoped<IFuenteInsumos, FuenteQueFalla>();
            s.AddSingleton(new OpcionesReintentoCorrida { Esperas = [espera] });
        }));
        return await rota.Services.GetRequiredService<ProcesadorCorrida>().ProcesarSiguienteAsync(inst, default);
    }

    [Fact]
    public async Task Corrida_envenenada_queda_fallida_y_libera_el_periodo()
    {
        var (e, _, periodo) = await _c.Mundo("cor-veneno", 1);
        var calc = Calcula(e);
        var id = await Lanzar(calc, periodo);

        // Primera falla: sigue EnProceso, cuenta el intento y espera antes de reintentar (no se reintenta dentro de la espera).
        Assert.False(await ProcesarRoto(e.Inst, TimeSpan.FromHours(1)));
        var c = await Corrida(e.CVer, periodo, id);
        Assert.Equal("EnProceso", c.GetProperty("estado").GetString());
        Assert.Equal(1, c.GetProperty("intentos").GetInt32());
        Assert.Equal("fallo_armado", c.GetProperty("codigoError").GetString());
        Assert.False(await ProcesarRoto(e.Inst, TimeSpan.FromHours(1)));
        Assert.Equal(1, (await Corrida(e.CVer, periodo, id)).GetProperty("intentos").GetInt32());
        // Mientras siga en curso, el periodo no admite otra.
        Assert.Equal(HttpStatusCode.Conflict, (await calc.PostAsJsonAsync("/planillas/corridas", new { periodoId = periodo })).StatusCode);

        // Vencida la espera (aqui, sin espera): la tercera falla la deja Fallida.
        await _c.S.Ejecutar("UPDATE planilla.corrida SET proximo_intento_en = now() - interval '1 second' WHERE id = @id", ("id", id));
        Assert.False(await ProcesarRoto(e.Inst, TimeSpan.Zero));
        Assert.Equal(2, (await Corrida(e.CVer, periodo, id)).GetProperty("intentos").GetInt32());
        Assert.False(await ProcesarRoto(e.Inst, TimeSpan.Zero));
        c = await Corrida(e.CVer, periodo, id);
        Assert.Equal("Fallida", c.GetProperty("estado").GetString());
        Assert.Equal(3, c.GetProperty("intentos").GetInt32());
        Assert.Equal("fallo_armado", c.GetProperty("codigoError").GetString());
        Assert.False(string.IsNullOrEmpty(c.GetProperty("mensajeError").GetString()));
        Assert.False(await ProcesarRoto(e.Inst, TimeSpan.Zero)); // terminal: ya no se toma

        await using (var db = e.D.Admin())
        {
            var b = Assert.Single(await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == e.Inst && x.Accion == "corrida_fallida").ToListAsync());
            Assert.Equal(id.ToString(), b.EntidadId);
            Assert.Contains("fallo_armado", b.ValorAnterior);
            Assert.DoesNotContain("800000", b.ValorAnterior);
        }

        // La Fallida libera el periodo: una nueva se acepta y termina.
        var nueva = await Lanzar(calc, periodo);
        Assert.Equal(1, await Procesar(e.Inst));
        Assert.Equal("Terminada", (await Corrida(e.CVer, periodo, nueva)).GetProperty("estado").GetString());
        Assert.Equal("Fallida", (await Corrida(e.CVer, periodo, id)).GetProperty("estado").GetString());
    }

    private async Task<long> Plus(SemillaInsumos.Entorno e, long persona, string nombreConcepto, decimal monto, string estado = "Aprobado")
    {
        var concepto = await _c.Concepto(e, nombreConcepto);
        var plus = await _c.S.Escalar<long>(
            @"INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, concepto_id, creado_por, creado_en)
              VALUES (@i, @c, 'Plus', 'Anios', true, @k, @u, now()) RETURNING id",
            ("i", e.Inst), ("c", nombreConcepto), ("k", concepto), ("u", e.Calc));
        return await _c.S.Escalar<long>(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, monto, respaldo, vigente_desde,
                estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
              VALUES (@i, @p, @pl, 1, @m, 'Acuerdo', DATE '2027-01-01', @e, @u, now(), @r, CASE WHEN @e = 'Aprobado' THEN now() END) RETURNING id",
            ("i", e.Inst), ("p", persona), ("pl", plus), ("m", monto), ("e", estado), ("u", e.Calc), ("r", estado == "Aprobado" ? e.Rev : DBNull.Value));
    }

    [Fact]
    public async Task Diferencia_empareja_por_concepto()
    {
        var (e, ps, periodo) = await _c.Mundo("cor-difcon", 1);
        // El plus nuevo (B) se registra primero (id menor, sale antes en el orden) pero se aprueba despues de la primera corrida.
        var nuevo = await Plus(e, ps[0].Id, "PLUS_B_" + e.Inst, 20_000m, "Propuesto");
        await Plus(e, ps[0].Id, "PLUS_A_" + e.Inst, 50_000m);
        var calc = Calcula(e);
        var primera = await Lanzar(calc, periodo);
        await Procesar(e.Inst);

        await _c.S.Ejecutar("UPDATE planilla.componente_persona SET estado = 'Aprobado', resuelto_por = @r, resuelto_en = now() WHERE id = @id",
            ("r", e.Rev), ("id", nuevo));
        var segunda = await Lanzar(calc, periodo);
        await Procesar(e.Inst);

        var rid = (await Resultados(e.CVer, segunda)).GetProperty("resultados")[0].GetProperty("id").GetInt64();
        var d = await Json(await e.CVer.GetAsync($"/planillas/resultados/{rid}"));
        Assert.Equal(primera, d.GetProperty("corridaAnteriorId").GetInt64());
        var pagos = d.GetProperty("grupos").EnumerateArray().Single(g => g.GetProperty("clase").GetString() == "Pago").GetProperty("lineas")
            .EnumerateArray().Where(l => l.GetProperty("origen").GetString() == "Componente")
            .ToDictionary(l => l.GetProperty("descripcion").GetString()!, l => (Monto: l.GetProperty("monto").GetString(), Dif: l.GetProperty("diferencia").GetString()));
        Assert.Equal(("50000.00", "0.00"), pagos["PLUS_A_" + e.Inst]);
        Assert.Equal(("20000.00", "20000.00"), pagos["PLUS_B_" + e.Inst]);
        Assert.Empty(d.GetProperty("lineasRetiradas").EnumerateArray());
    }

    [Fact]
    public async Task Persona_con_excepcion_queda_error_interno_y_la_corrida_termina()
    {
        var (e, ps, periodo) = await _c.Mundo("cor-excep", 3);
        // Un plus enorme: el bruto no cabe en numeric(18,2) y el guardado de esa persona lanza una excepcion.
        await Plus(e, ps[1].Id, "PLUS_X_" + e.Inst, 9_999_999_999_999_999.00m);
        var id = await Lanzar(Calcula(e), periodo);
        Assert.Equal(1, await Procesar(e.Inst));

        var c = await Corrida(e.CVer, periodo, id);
        Assert.Equal("Terminada", c.GetProperty("estado").GetString());
        Assert.Equal(3, c.GetProperty("listas").GetInt32());
        Assert.Equal(0, c.GetProperty("intentos").GetInt32());
        var filas = (await Resultados(e.CVer, id)).GetProperty("resultados").EnumerateArray().ToList();
        var mal = Assert.Single(filas, f => f.GetProperty("conError").GetBoolean());
        Assert.Equal(ps[1].Id, mal.GetProperty("personaId").GetInt64());
        Assert.Equal("error_interno", mal.GetProperty("codigoError").GetString());
        Assert.Equal("0.00", mal.GetProperty("bruto").GetString());
        Assert.DoesNotMatch("[0-9]", mal.GetProperty("mensajeError").GetString()!);
        Assert.Equal(2, filas.Count(f => !f.GetProperty("conError").GetBoolean() && f.GetProperty("neto").GetString() == Neto));
        // Se guardaron los insumos leidos de la persona con error (con su huella) y ninguna linea.
        Assert.Equal(0L, await _c.S.Escalar<long>("SELECT count(*) FROM planilla.resultado_linea WHERE resultado_id = @r", ("r", mal.GetProperty("id").GetInt64())));
        Assert.Matches("^[0-9a-f]{64}$", await _c.S.Escalar<string>("SELECT huella FROM planilla.resultado_persona WHERE id = @r", ("r", mal.GetProperty("id").GetInt64())));
    }
}
