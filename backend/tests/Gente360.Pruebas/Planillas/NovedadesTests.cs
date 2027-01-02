using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 33 (HU-PLA-07, 09): novedades de planilla por API. Las manuales exigen concepto de pago general y monto o cantidad, y
/// las aprueba otra persona; las recibidas de Gente 360 no se editan ni se anulan; nada se borra.
/// </summary>
public class NovedadesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record NovedadDto(long Id, long PersonaId, string Persona, string Origen, string OrigenId, int Version, string Tipo,
        DateOnly FechaRige, System.Text.Json.JsonElement Detalle, long? ConceptoId, string? Monto, string? Cantidad, string Estado, string? Mensaje,
        long? RegistradoPor);
    private sealed record ResultadoDto(int Nuevas, int Versionadas, int SinCambio, int ConError);
    private sealed record ConceptoDto(long Id);

    private sealed record Entorno(DatosTenant D, long Inst, long Persona, HttpClient Cfg, HttpClient Calc, HttpClient Rev, HttpClient Ver,
        long UsuarioCalc, long UsuarioRev);

    private static string Codigo(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private async Task<Entorno> Escenario(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
        var cfg = await d.UsuarioPlanilla(inst, $"cfg@{codigo}.test", "ver", "configurar");
        var calc = await d.UsuarioPlanilla(inst, $"calc@{codigo}.test", "ver", "calcular");
        var rev = await d.UsuarioPlanilla(inst, $"rev@{codigo}.test", "ver", "revisar");
        var ver = await d.UsuarioPlanilla(inst, $"ver@{codigo}.test", "ver");
        return new Entorno(d, inst, await Persona(d, inst, codigo), d.Cliente(cfg, inst), d.Cliente(calc, inst), d.Cliente(rev, inst),
            d.Cliente(ver, inst), calc, rev);
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "1-" + codigo, Nombre = "Ana",
            PrimerApellido = "Mora", Estado = EstadoPersona.Activo, FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Concepto(HttpClient cfg, string naturaleza = "Pago", string? origen = null)
    {
        var cod = Codigo("CO");
        var cuerpo = new Dictionary<string, object?>
        {
            ["codigo"] = cod, ["nombre"] = "Concepto " + cod, ["naturaleza"] = naturaleza, ["cotiza"] = true, ["gravaRenta"] = true,
            ["sumaAguinaldo"] = true, ["sumaSalarioEscolar"] = true, ["permiteSalarioGlobal"] = true, ["tipoCalculo"] = "CantidadPorValor",
            ["orden"] = 20, ["norma"] = "Norma de prueba", ["vigenteDesde"] = "2020-01-01",
        };
        if (origen is not null) cuerpo["origen"] = origen;
        if (naturaleza == "Rebajo") cuerpo["claseRebajo"] = "Voluntario";
        var r = await cfg.PostAsJsonAsync("/planillas/conceptos", cuerpo);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<ConceptoDto>())!.Id;
    }

    private static Task<HttpResponseMessage> Registrar(HttpClient c, long persona, long concepto, string? monto = "15000.50", string? cantidad = null,
        string motivo = "Pago de dietas de marzo", string fecha = "2027-03-15") =>
        c.PostAsJsonAsync("/planillas/novedades", new { personaId = persona, conceptoId = concepto, fechaRige = fecha, monto, cantidad, motivo });

    private static async Task<NovedadDto> RegistrarOk(HttpClient c, long persona, long concepto, string? monto = "15000.50", string? cantidad = null)
    {
        var r = await Registrar(c, persona, concepto, monto, cantidad);
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<NovedadDto>())!;
    }

    private static async Task<List<NovedadDto>> Listar(HttpClient c, string consulta = "") =>
        (await c.GetFromJsonAsync<List<NovedadDto>>("/planillas/novedades" + consulta))!;

    private async Task<NpgsqlConnection> ConexionApp(long institucion)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", institucion.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    private async Task<string> EnBd(long inst, string sql, params (string Nombre, object Valor)[] parametros)
    {
        await using var cn = await ConexionApp(inst);
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in parametros) cmd.Parameters.AddWithValue(n, v);
        return (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState;
    }

    [Fact]
    public async Task Novedad_manual_exige_concepto_de_pago_y_monto_o_cantidad()
    {
        var e = await Escenario("nov-man");
        var concepto = await Concepto(e.Cfg);
        Assert.Equal(HttpStatusCode.BadRequest, (await Registrar(e.Calc, e.Persona, concepto, monto: "100.00", cantidad: "2")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Registrar(e.Calc, e.Persona, concepto, monto: null, cantidad: null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Registrar(e.Calc, e.Persona, concepto, monto: "0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Registrar(e.Calc, e.Persona, concepto, monto: "1,5")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Registrar(e.Calc, e.Persona, concepto, motivo: " ")).StatusCode);
        var rebajo = await Concepto(e.Cfg, naturaleza: "Rebajo");
        Assert.Equal(HttpStatusCode.BadRequest, (await Registrar(e.Calc, e.Persona, rebajo)).StatusCode);

        var porMonto = await RegistrarOk(e.Calc, e.Persona, concepto);
        Assert.Equal(("Manual", "PagoManual", "Propuesta", "15000.50", (string?)null, concepto, e.UsuarioCalc, "Ana Mora"),
            (porMonto.Origen, porMonto.Tipo, porMonto.Estado, porMonto.Monto, porMonto.Cantidad, porMonto.ConceptoId, porMonto.RegistradoPor, porMonto.Persona));
        var porCantidad = await RegistrarOk(e.Calc, e.Persona, concepto, monto: null, cantidad: "3.5");
        Assert.Equal(((string?)null, "3.50"), (porCantidad.Monto, porCantidad.Cantidad));

        await using var db = e.D.Admin();
        var b = await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == e.Inst && x.Accion == "novedad_registrada").ToListAsync();
        Assert.Equal(2, b.Count);
        Assert.All(b, x => Assert.DoesNotContain("15000", (x.ValorAnterior ?? "") + (x.ValorNuevo ?? "")));
    }

    [Fact]
    public async Task Novedad_manual_con_concepto_de_carrera_o_salario_base_la_rechaza_la_bd()
    {
        var e = await Escenario("nov-car");
        var carrera = await Concepto(e.Cfg, origen: "CarreraProfesional");
        var salarioBase = await Concepto(e.Cfg, origen: "SalarioBase");
        Assert.Equal(HttpStatusCode.BadRequest, (await Registrar(e.Calc, e.Persona, carrera)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Registrar(e.Calc, e.Persona, salarioBase)).StatusCode);

        foreach (var concepto in new[] { carrera, salarioBase })
            Assert.Equal("23503", await EnBd(e.Inst,
                @"INSERT INTO planilla.novedad_planilla (institucion_id, persona_id, origen, origen_id, version, huella, tipo, fecha_rige, detalle,
                    concepto_id, monto, estado, registrado_por, registrado_en)
                  VALUES (@i, @p, 'Manual', 'x1', 1, '', 'PagoManual', DATE '2027-03-01', '{}', @c, 10, 'Propuesta', @u, now())",
                ("i", e.Inst), ("p", e.Persona), ("c", concepto), ("u", e.UsuarioCalc)));
    }

    [Fact]
    public async Task Nadie_aprueba_una_novedad_sobre_si_mismo()
    {
        var e = await Escenario("nov-self");
        var concepto = await Concepto(e.Cfg);
        // la persona de la novedad es la ligada (y confirmada) al usuario que revisa
        var usuarioRevisa = await e.D.UsuarioPlanilla(e.Inst, "yo@nov-self.test", "ver", "revisar");
        await using (var db = e.D.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_id = {0} WHERE id = {1}; UPDATE usuario SET persona_confirmada_id = persona_id WHERE id = {1}",
                e.Persona, usuarioRevisa);
        var yo = e.D.Cliente(usuarioRevisa, e.Inst);
        var n = await RegistrarOk(e.Calc, e.Persona, concepto);

        Assert.Equal(HttpStatusCode.Forbidden, (await yo.PostAsync($"/planillas/novedades/{n.Id}/aprobar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await yo.PostAsync($"/planillas/novedades/{n.Id}/rechazar", null)).StatusCode);
        Assert.Equal("Propuesta", (await Listar(e.Ver)).Single(x => x.Id == n.Id).Estado);

        // la BD tampoco: escribir directo con el usuario de esa persona como resolutor
        Assert.Equal("23514", await EnBd(e.Inst,
            "UPDATE planilla.novedad_planilla SET estado = 'Aprobada', resuelto_por = @u, resuelto_en = now() WHERE id = @id",
            ("u", usuarioRevisa), ("id", n.Id)));

        // otra persona si puede
        Assert.Equal(HttpStatusCode.OK, (await e.Rev.PostAsync($"/planillas/novedades/{n.Id}/aprobar", null)).StatusCode);
    }

    [Fact]
    public async Task Quien_registra_no_aprueba()
    {
        var e = await Escenario("nov-dos");
        var concepto = await Concepto(e.Cfg);
        var ambos = e.D.Cliente(await e.D.UsuarioPlanilla(e.Inst, "ambos@nov-dos.test", "ver", "calcular", "revisar"), e.Inst);
        var propia = await RegistrarOk(ambos, e.Persona, concepto);
        foreach (var accion in new[] { "aprobar", "rechazar" })
        {
            var rm = await ambos.PostAsync($"/planillas/novedades/{propia.Id}/{accion}", null);
            Assert.Equal(HttpStatusCode.Forbidden, rm.StatusCode);
            Assert.Contains("misma_persona", await rm.Content.ReadAsStringAsync());
        }

        var n = await RegistrarOk(e.Calc, e.Persona, concepto);
        var r = await e.Rev.PostAsync($"/planillas/novedades/{n.Id}/aprobar", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Aprobada", (await r.Content.ReadFromJsonAsync<NovedadDto>())!.Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await e.Rev.PostAsync($"/planillas/novedades/{n.Id}/rechazar", null)).StatusCode);

        var otra = await RegistrarOk(e.Calc, e.Persona, concepto);
        Assert.Equal(HttpStatusCode.OK, (await e.Rev.PostAsync($"/planillas/novedades/{otra.Id}/rechazar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await e.Rev.PostAsync($"/planillas/novedades/{otra.Id}/aprobar", null)).StatusCode);

        // la BD tampoco deja que quien registra la resuelva
        Assert.Equal("23514", await EnBd(e.Inst,
            "UPDATE planilla.novedad_planilla SET estado = 'Aprobada', resuelto_por = registrado_por, resuelto_en = now() WHERE id = @id",
            ("id", propia.Id)));

        await using var db = e.D.Admin();
        var acciones = await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == e.Inst).Select(x => x.Accion).ToListAsync();
        Assert.Contains("novedad_aprobada", acciones);
        Assert.Contains("novedad_rechazada", acciones);
    }

    [Fact]
    public async Task Novedad_recibida_de_gente360_no_se_edita_ni_se_anula()
    {
        var e = await Escenario("nov-rec");
        await using (var db = e.D.Admin())
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = e.Inst, PersonaId = e.Persona, Puesto = "Analista", Clase = "Profesional", Jornada = "Completa",
                Condicion = Condicion.Propiedad, VigenciaDesde = new DateOnly(2026, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var s = await e.Calc.PostAsync("/planillas/novedades/sincronizar", null);
        Assert.Equal(HttpStatusCode.OK, s.StatusCode);
        Assert.Equal(new ResultadoDto(1, 0, 0, 0), await s.Content.ReadFromJsonAsync<ResultadoDto>());
        var recibida = Assert.Single(await Listar(e.Ver));
        Assert.Equal(("Nombramiento", "Ingreso", "Recibida", "Analista"), (recibida.Origen, recibida.Tipo, recibida.Estado,
            recibida.Detalle.GetProperty("puesto").GetString()));

        var r = await e.Calc.PostAsync($"/planillas/novedades/{recibida.Id}/anular", null);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await e.Rev.PostAsync($"/planillas/novedades/{recibida.Id}/aprobar", null)).StatusCode);

        Assert.Equal("23514", await EnBd(e.Inst, "UPDATE planilla.novedad_planilla SET fecha_rige = DATE '2026-02-01' WHERE id = @id", ("id", recibida.Id)));
        Assert.Equal("23514", await EnBd(e.Inst, "UPDATE planilla.novedad_planilla SET estado = 'Anulada', anulada_en = now() WHERE id = @id", ("id", recibida.Id)));
        Assert.Equal("42501", await EnBd(e.Inst, "DELETE FROM planilla.novedad_planilla WHERE id = @id", ("id", recibida.Id)));

        await using var adm = e.D.Admin();
        Assert.True(await adm.Bitacora.AnyAsync(x => x.InstitucionId == e.Inst && x.Accion == "novedades_sincronizadas"));
    }

    [Fact]
    public async Task Anular_conserva_la_fila_con_anulada_en()
    {
        var e = await Escenario("nov-anu");
        var concepto = await Concepto(e.Cfg);
        var propuesta = await RegistrarOk(e.Calc, e.Persona, concepto);
        var aprobada = await RegistrarOk(e.Calc, e.Persona, concepto, monto: null, cantidad: "2");
        Assert.Equal(HttpStatusCode.OK, (await e.Rev.PostAsync($"/planillas/novedades/{aprobada.Id}/aprobar", null)).StatusCode);
        var rechazada = await RegistrarOk(e.Calc, e.Persona, concepto);
        Assert.Equal(HttpStatusCode.OK, (await e.Rev.PostAsync($"/planillas/novedades/{rechazada.Id}/rechazar", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await e.Rev.PostAsync($"/planillas/novedades/{propuesta.Id}/anular", null)).StatusCode);
        // la propuesta la anula calcular; la aprobada, revisar
        foreach (var (id, c) in new[] { (propuesta.Id, e.Calc), (aprobada.Id, e.Rev) })
        {
            var r = await c.PostAsync($"/planillas/novedades/{id}/anular", null);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Equal("Anulada", (await r.Content.ReadFromJsonAsync<NovedadDto>())!.Estado);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await e.Calc.PostAsync($"/planillas/novedades/{rechazada.Id}/anular", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await e.Calc.PostAsync($"/planillas/novedades/{propuesta.Id}/anular", null)).StatusCode);

        var anuladas = await Listar(e.Ver, "?estado=Anulada");
        Assert.Equal(2, anuladas.Count);
        Assert.Equal(3, (await Listar(e.Ver, $"?personaId={e.Persona}")).Count);
        Assert.Empty(await Listar(e.Ver, "?desde=2027-04-01"));
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Ver.GetAsync("/planillas/novedades?estado=Inventado")).StatusCode);

        await using var cn = await ConexionApp(e.Inst);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM planilla.novedad_planilla WHERE id = ANY(@ids) AND anulada_en IS NOT NULL", cn);
        cmd.Parameters.AddWithValue("ids", new[] { propuesta.Id, aprobada.Id });
        Assert.Equal(2L, (long)(await cmd.ExecuteScalarAsync())!);
        await using var db = e.D.Admin();
        Assert.Equal(2, await db.Bitacora.CountAsync(x => x.InstitucionId == e.Inst && x.Accion == "novedad_anulada"));
    }

    private async Task<(string Estado, long? AnuladaPor)> Fila(long inst, long id)
    {
        await using var cn = await ConexionApp(inst);
        await using var cmd = new NpgsqlCommand("SELECT estado, anulada_por FROM planilla.novedad_planilla WHERE id = @id", cn);
        cmd.Parameters.AddWithValue("id", id);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        return (rd.GetString(0), rd.IsDBNull(1) ? null : rd.GetInt64(1));
    }

    [Fact]
    public async Task Anular_novedad_aprobada_exige_revisar()
    {
        var e = await Escenario("nov-anu-rev");
        var concepto = await Concepto(e.Cfg);
        var aprobada = await RegistrarOk(e.Calc, e.Persona, concepto);
        Assert.Equal(HttpStatusCode.OK, (await e.Rev.PostAsync($"/planillas/novedades/{aprobada.Id}/aprobar", null)).StatusCode);

        // calcular registra y retira su propuesta, pero no deshace lo que aprobaron dos personas
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Calc.PostAsync($"/planillas/novedades/{aprobada.Id}/anular", null)).StatusCode);
        Assert.Equal("Aprobada", (await Fila(e.Inst, aprobada.Id)).Estado);
        // solo ver tampoco
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Ver.PostAsync($"/planillas/novedades/{aprobada.Id}/anular", null)).StatusCode);

        var r = await e.Rev.PostAsync($"/planillas/novedades/{aprobada.Id}/anular", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Anulada", (await Fila(e.Inst, aprobada.Id)).Estado);
    }

    [Fact]
    public async Task Nadie_anula_una_novedad_sobre_si_mismo()
    {
        var e = await Escenario("nov-anu-self");
        var concepto = await Concepto(e.Cfg);
        // usuario con calcular y revisar ligado (y confirmado) a la persona de la novedad
        var yoId = await e.D.UsuarioPlanilla(e.Inst, "yo@nov-anu-self.test", "ver", "calcular", "revisar");
        await using (var db = e.D.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_id = {0} WHERE id = {1}; UPDATE usuario SET persona_confirmada_id = persona_id WHERE id = {1}",
                e.Persona, yoId);
        var yo = e.D.Cliente(yoId, e.Inst);
        var propuesta = await RegistrarOk(e.Calc, e.Persona, concepto);
        var aprobada = await RegistrarOk(e.Calc, e.Persona, concepto);
        Assert.Equal(HttpStatusCode.OK, (await e.Rev.PostAsync($"/planillas/novedades/{aprobada.Id}/aprobar", null)).StatusCode);

        foreach (var (id, estado) in new[] { (propuesta.Id, "Propuesta"), (aprobada.Id, "Aprobada") })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await yo.PostAsync($"/planillas/novedades/{id}/anular", null)).StatusCode);
            Assert.Equal(estado, (await Fila(e.Inst, id)).Estado);
            // la BD tampoco: anular directo con el usuario de esa persona
            Assert.Equal("23514", await EnBd(e.Inst,
                "UPDATE planilla.novedad_planilla SET estado = 'Anulada', anulada_en = now(), anulada_por = @u WHERE id = @id",
                ("u", yoId), ("id", id)));
        }
    }

    [Fact]
    public async Task Anular_registra_quien_anula()
    {
        var e = await Escenario("nov-anu-quien");
        var concepto = await Concepto(e.Cfg);
        var propuesta = await RegistrarOk(e.Calc, e.Persona, concepto);
        var aprobada = await RegistrarOk(e.Calc, e.Persona, concepto);
        Assert.Equal(HttpStatusCode.OK, (await e.Rev.PostAsync($"/planillas/novedades/{aprobada.Id}/aprobar", null)).StatusCode);

        // anulada_en y anulada_por van juntas: la BD rechaza una sin la otra
        Assert.Equal("23514", await EnBd(e.Inst,
            "UPDATE planilla.novedad_planilla SET estado = 'Anulada', anulada_en = now() WHERE id = @id", ("id", propuesta.Id)));
        Assert.Equal("23514", await EnBd(e.Inst,
            "UPDATE planilla.novedad_planilla SET estado = 'Anulada', anulada_por = @u WHERE id = @id", ("u", e.UsuarioCalc), ("id", propuesta.Id)));

        Assert.Equal(HttpStatusCode.OK, (await e.Calc.PostAsync($"/planillas/novedades/{propuesta.Id}/anular", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await e.Rev.PostAsync($"/planillas/novedades/{aprobada.Id}/anular", null)).StatusCode);
        Assert.Equal(("Anulada", (long?)e.UsuarioCalc), await Fila(e.Inst, propuesta.Id));
        Assert.Equal(("Anulada", (long?)e.UsuarioRev), await Fila(e.Inst, aprobada.Id));

        // ya anulada, quien anula no se reescribe
        Assert.Equal("23514", await EnBd(e.Inst,
            "UPDATE planilla.novedad_planilla SET anulada_por = @u WHERE id = @id", ("u", e.UsuarioRev), ("id", propuesta.Id)));

        await using var db = e.D.Admin();
        var b = await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == e.Inst && x.Accion == "novedad_anulada")
            .OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(new long?[] { e.UsuarioCalc, e.UsuarioRev }, b.Select(x => x.UsuarioId).ToArray());
        Assert.Contains($"\"anuladaPor\":{e.UsuarioRev}", b[1].ValorAnterior);
        Assert.All(b, x => Assert.DoesNotContain("15000", (x.ValorAnterior ?? "") + (x.ValorNuevo ?? "")));
    }

    [Fact]
    public async Task Sincronizar_exige_calcular_y_listar_solo_ver()
    {
        var e = await Escenario("nov-perm");
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Ver.PostAsync("/planillas/novedades/sincronizar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Rev.PostAsync("/planillas/novedades/sincronizar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await e.Calc.PostAsync("/planillas/novedades/sincronizar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await e.Ver.GetAsync("/planillas/novedades")).StatusCode);

        var concepto = await Concepto(e.Cfg);
        Assert.Equal(HttpStatusCode.Forbidden, (await Registrar(e.Ver, e.Persona, concepto)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Registrar(e.Rev, e.Persona, concepto)).StatusCode);
        var n = await RegistrarOk(e.Calc, e.Persona, concepto);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Ver.PostAsync($"/planillas/novedades/{n.Id}/aprobar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Calc.PostAsync($"/planillas/novedades/{n.Id}/aprobar", null)).StatusCode);
    }

    [Fact]
    public async Task Otra_institucion_no_ve_novedades()
    {
        var a = await Escenario("nov-aislaA");
        var b = await Escenario("nov-aislaB");
        var conceptoA = await Concepto(a.Cfg);
        var conceptoB = await Concepto(b.Cfg);
        var ajena = await RegistrarOk(b.Calc, b.Persona, conceptoB);

        Assert.Empty(await Listar(a.Ver));
        Assert.Empty(await Listar(a.Ver, $"?personaId={b.Persona}"));
        Assert.Equal(HttpStatusCode.NotFound, (await a.Rev.PostAsync($"/planillas/novedades/{ajena.Id}/aprobar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Rev.PostAsync($"/planillas/novedades/{ajena.Id}/rechazar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Calc.PostAsync($"/planillas/novedades/{ajena.Id}/anular", null)).StatusCode);
        // persona o concepto de otra institucion
        Assert.Equal(HttpStatusCode.NotFound, (await Registrar(a.Calc, b.Persona, conceptoA)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Registrar(a.Calc, a.Persona, conceptoB)).StatusCode);
    }

    [Fact]
    public async Task Admin_sin_permiso_reservado_recibe_403()
    {
        var e = await Escenario("nov-admin");
        var admin = e.D.Cliente(await e.D.Usuario(e.Inst, "adm@nov-admin.test", admin: true), e.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/planillas/novedades")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync("/planillas/novedades/sincronizar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Registrar(admin, e.Persona, 1)).StatusCode);
    }
}
