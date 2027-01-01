using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 33.2 (HU-PLA-09): pluses reconocidos a la persona. Se proponen con planilla.calcular y se resuelven en la bandeja
/// "Por revisar" (otra persona, nunca sobre sus propios datos). Regla del salario global en los dos ordenes; aprobar un plus
/// no cierra otro plus ni el esquema.
/// </summary>
public class ComponentePersonaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record ComponenteDto(long Id, long PlusId, string CodigoPlus, string TipoPlus, string Cantidad, string? Monto, string Respaldo,
        DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado, long PropuestoPor, DateTimeOffset PropuestoEn, string? MotivoRechazo);
    private sealed record VersionDto(long Id);
    private sealed record ConceptoDto(long Id, List<VersionDto> Versiones);
    private sealed record PlusDto(long Id, string Codigo);

    /// <summary>Persona = sujeto; PersonaRevisa = la persona ligada (y confirmada) al usuario que revisa.</summary>
    private sealed record Mundo(DatosTenant D, long Inst, long Persona, long PersonaRevisa, long UsuarioCalcula, long UsuarioRevisa,
        HttpClient Calcula, HttpClient Revisa, HttpClient Configura, HttpClient Ver);

    private static string Codigo(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private static async Task<long> CrearPersona(DatosTenant d, long inst, string num)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = num, Nombre = "Nombre " + num, PrimerApellido = "Prueba",
            Estado = EstadoPersona.Activo, FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<Mundo> Armar(string cod)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(cod);
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
        var p1 = await CrearPersona(d, inst, cod + "-1");
        var p3 = await CrearPersona(d, inst, cod + "-3");
        var revisa = await d.UsuarioPlanilla(inst, $"r@{cod}.test", "ver", "revisar", "calcular");
        var calcula = await d.UsuarioPlanilla(inst, $"c@{cod}.test", "ver", "calcular");
        var configura = await d.UsuarioPlanilla(inst, $"g@{cod}.test", "ver", "configurar");
        var ver = await d.UsuarioPlanilla(inst, $"v@{cod}.test", "ver");
        // Quien revisa es la persona p3, con el vinculo confirmado como lo haria una custodia (R11).
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_id = {0} WHERE id = {1}; UPDATE usuario SET persona_confirmada_id = persona_id WHERE id = {1}",
                p3, revisa);
        return new Mundo(d, inst, p1, p3, calcula, revisa, d.Cliente(calcula, inst), d.Cliente(revisa, inst), d.Cliente(configura, inst), d.Cliente(ver, inst));
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        var t = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode} {t}");
        return t.Length == 0 ? default : JsonDocument.Parse(t).RootElement.Clone();
    }

    private static async Task<string> Codigo409(HttpResponseMessage r)
    {
        var t = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.Conflict, $"{(int)r.StatusCode} {t}");
        return t;
    }

    /// <summary>Plus del tipo dado con concepto aprobado y vigente desde 2020 (permiteSalarioGlobal segun se pida), o sin concepto.</summary>
    private static async Task<PlusDto> PlusListo(Mundo m, string tipo = "Anios", bool global = true, bool conConcepto = true)
    {
        var r = await m.Configura.PostAsJsonAsync("/planillas/pluses", new { codigo = Codigo("PL"), descripcion = "Plus de prueba", tipo });
        var plus = (await Json(r, HttpStatusCode.Created)).Deserialize<PlusDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        if (!conConcepto) return plus;
        var cod = Codigo("CO");
        var c = await m.Configura.PostAsJsonAsync("/planillas/conceptos", new Dictionary<string, object?>
        {
            ["codigo"] = cod, ["nombre"] = "Concepto " + cod, ["naturaleza"] = "Pago", ["cotiza"] = true, ["gravaRenta"] = true,
            ["sumaAguinaldo"] = true, ["sumaSalarioEscolar"] = true, ["permiteSalarioGlobal"] = global, ["tipoCalculo"] = "CantidadPorValor",
            ["orden"] = 20, ["norma"] = "Norma de prueba", ["vigenteDesde"] = "2020-01-01",
        });
        var concepto = (await Json(c, HttpStatusCode.Created)).Deserialize<ConceptoDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        await Json(await m.Revisa.PostAsync($"/planillas/conceptos/versiones/{concepto.Versiones[0].Id}/aprobar", null));
        await Json(await m.Configura.PutAsJsonAsync($"/planillas/pluses/{plus.Id}/concepto", new { conceptoId = concepto.Id }));
        return plus;
    }

    private static Task<HttpResponseMessage> Reconocer(HttpClient c, long persona, long plus, string desde = "2027-01-01", string cantidad = "5",
        string? monto = null, string respaldo = "Acuerdo 7-2027") =>
        c.PostAsJsonAsync($"/planillas/personas/{persona}/componentes", new { plusId = plus, cantidad, monto, respaldo, vigenteDesde = desde });

    private static async Task<ComponenteDto> ReconocerOk(HttpClient c, long persona, long plus, string desde = "2027-01-01", string cantidad = "5",
        string? monto = null) =>
        (await Json(await Reconocer(c, persona, plus, desde, cantidad, monto), HttpStatusCode.Created))
            .Deserialize<ComponenteDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static async Task<List<ComponenteDto>> Listar(HttpClient c, long persona) =>
        (await c.GetFromJsonAsync<List<ComponenteDto>>($"/planillas/personas/{persona}/componentes"))!;

    private static async Task<JsonElement> Fila(HttpClient revisa, string tipo, long id) =>
        (await Json(await revisa.GetAsync("/planillas/revision"))).EnumerateArray()
            .Single(x => x.GetProperty("tipo").GetString() == tipo && x.GetProperty("id").GetInt64() == id);

    private static Task<HttpResponseMessage> Resolver(HttpClient c, string tipo, long id, DateTimeOffset propuestoEn, string accion, string? motivo = null) =>
        c.PostAsJsonAsync($"/planillas/revision/{tipo}/{id}/{accion}", new { propuestoEn, motivo });

    private static Task<HttpResponseMessage> Aprobar(HttpClient c, ComponenteDto x) => Resolver(c, "componente", x.Id, x.PropuestoEn, "aprobar");

    private static async Task<ComponenteDto> Aprobado(Mundo m, long plus, string desde = "2027-01-01")
    {
        var c = await ReconocerOk(m.Calcula, m.Persona, plus, desde);
        await Json(await Aprobar(m.Revisa, c), HttpStatusCode.NoContent);
        return c;
    }

    private static async Task<(long Id, DateTimeOffset PropuestoEn)> Perfil(Mundo m, string esquema, string desde)
    {
        var p = await Json(await m.Calcula.PostAsJsonAsync($"/planillas/personas/{m.Persona}/perfiles",
            new { esquema, respaldo = "Resolucion 1", vigenteDesde = desde }), HttpStatusCode.Created);
        // la version guardada (microsegundos) se lee de la bandeja, como lo hace la pantalla
        var id = p.GetProperty("id").GetInt64();
        return (id, (await Fila(m.Revisa, "perfil", id)).GetProperty("propuestoEn").GetDateTimeOffset());
    }

    private static async Task PerfilAprobado(Mundo m, string esquema, string desde)
    {
        var (id, en) = await Perfil(m, esquema, desde);
        await Json(await Resolver(m.Revisa, "perfil", id, en, "aprobar"), HttpStatusCode.NoContent);
    }

    private static Task<HttpResponseMessage> Cerrar(HttpClient c, long id, string hasta) =>
        c.PostAsJsonAsync($"/planillas/componentes/{id}/cerrar", new { hasta });

    private async Task<string?> EnBd(long inst, string sql, params (string, object)[] valores)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn))
        {
            set.Parameters.AddWithValue("v", inst.ToString());
            await set.ExecuteNonQueryAsync();
        }
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (k, v) in valores) cmd.Parameters.AddWithValue(k, v);
        try { return (await cmd.ExecuteScalarAsync())?.ToString(); }
        catch (PostgresException ex) { return ex.SqlState; }
    }

    // ---------------------------------------------------------------- ciclo

    [Fact]
    public async Task Reconocer_plus_crea_propuesta_y_otra_persona_la_aprueba_desde_por_revisar()
    {
        var m = await Armar("cp-ok");
        var plus = await PlusListo(m);

        Assert.Equal(HttpStatusCode.Forbidden, (await Reconocer(m.Ver, m.Persona, plus.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reconocer(m.Calcula, m.Persona, plus.Id, cantidad: "0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reconocer(m.Calcula, m.Persona, plus.Id, cantidad: "1,5")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reconocer(m.Calcula, m.Persona, plus.Id, cantidad: "1.555")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reconocer(m.Calcula, m.Persona, plus.Id, monto: "-5")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reconocer(m.Calcula, m.Persona, plus.Id, respaldo: " ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reconocer(m.Calcula, m.Persona, plus.Id, respaldo: new string('x', 301))).StatusCode);

        var c = await ReconocerOk(m.Calcula, m.Persona, plus.Id, cantidad: "5.50", monto: "12345.67");
        Assert.Equal(("Propuesto", plus.Codigo, "Anios", "5.50", "12345.67", m.UsuarioCalcula), (c.Estado, c.CodigoPlus, c.TipoPlus, c.Cantidad, c.Monto, c.PropuestoPor));
        Assert.Equal(c.Id, Assert.Single(await Listar(m.Ver, m.Persona)).Id);
        // una sola propuesta pendiente por plus
        Assert.Equal(HttpStatusCode.Conflict, (await Reconocer(m.Calcula, m.Persona, plus.Id, "2027-02-01")).StatusCode);

        var fila = await Fila(m.Revisa, "componente", c.Id);
        Assert.Contains($"Plus {plus.Codigo}: 5.50", fila.GetProperty("detalle").GetString());
        Assert.Contains("12345.67", fila.GetProperty("detalle").GetString());
        Assert.Equal(JsonValueKind.Null, fila.GetProperty("impedimento").ValueKind);

        // aviso a quien revisa
        await using (var db = m.D.Admin())
            await new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db), new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db))
                .GenerarEventosAsync(m.Inst, DateTimeOffset.UtcNow);
        await using (var leer = m.D.Admin())
            Assert.True(await leer.Notificaciones.AnyAsync(x => x.InstitucionId == m.Inst && x.UsuarioId == m.UsuarioRevisa && x.Tipo == "planilla_insumo_por_revisar"));

        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m.Calcula, c)).StatusCode); // sin planilla.revisar
        Assert.Equal(HttpStatusCode.Conflict, (await Resolver(m.Revisa, "componente", c.Id, c.PropuestoEn.AddSeconds(-1), "aprobar")).StatusCode);
        await Json(await Aprobar(m.Revisa, c), HttpStatusCode.NoContent);
        Assert.Equal("Aprobado", Assert.Single(await Listar(m.Ver, m.Persona)).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Resolver(m.Revisa, "componente", c.Id, c.PropuestoEn, "rechazar", "tarde")).StatusCode);

        // rechazar deja el motivo
        var otro = await ReconocerOk(m.Calcula, m.Persona, (await PlusListo(m)).Id);
        await Json(await Resolver(m.Revisa, "componente", otro.Id, otro.PropuestoEn, "rechazar", "Sin respaldo suficiente"), HttpStatusCode.NoContent);
        var leido = (await Listar(m.Ver, m.Persona)).Single(x => x.Id == otro.Id);
        Assert.Equal(("Rechazado", "Sin respaldo suficiente"), (leido.Estado, leido.MotivoRechazo));
    }

    [Fact]
    public async Task Plus_inactivo_o_sin_concepto_da_409_plus_sin_concepto()
    {
        var m = await Armar("cp-sinc");
        var sinConcepto = await PlusListo(m, conConcepto: false);
        Assert.Contains("plus_sin_concepto", await Codigo409(await Reconocer(m.Calcula, m.Persona, sinConcepto.Id)));

        var inactivo = await PlusListo(m);
        await using (var db = m.D.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE planilla.plus_salarial SET activo = false WHERE id = {0}", inactivo.Id);
        Assert.Contains("plus_sin_concepto", await Codigo409(await Reconocer(m.Calcula, m.Persona, inactivo.Id)));
        Assert.Equal(HttpStatusCode.NotFound, (await Reconocer(m.Calcula, m.Persona, 999999999)).StatusCode);

        // tambien al aprobar: el plus pudo quedar inactivo despues de proponerlo
        var luego = await PlusListo(m);
        var c = await ReconocerOk(m.Calcula, m.Persona, luego.Id);
        await using (var db = m.D.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE planilla.plus_salarial SET activo = false WHERE id = {0}", luego.Id);
        Assert.Contains("plus_sin_concepto", await Codigo409(await Aprobar(m.Revisa, c)));
        Assert.Equal("Propuesto", (await Listar(m.Ver, m.Persona)).Single(x => x.Id == c.Id).Estado);
    }

    [Fact]
    public async Task Plus_de_tipo_puntos_no_se_reconoce_a_la_persona()
    {
        var m = await Armar("cp-pts");
        var plus = await PlusListo(m, "Puntos", conConcepto: false);
        var r = await Reconocer(m.Calcula, m.Persona, plus.Id);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("plus_puntos_desde_carrera", await r.Content.ReadAsStringAsync());
    }

    // ---------------------------------------------------------------- salario global

    [Fact]
    public async Task Con_perfil_global_un_plus_excluido_da_409()
    {
        var m = await Armar("cp-glob");
        await PerfilAprobado(m, "Global", "2027-01-01");
        var excluido = await PlusListo(m, global: false);
        Assert.Contains("componente_excluido_global", await Codigo409(await Reconocer(m.Calcula, m.Persona, excluido.Id)));
        // un perfil global que empieza DESPUES del componente tambien lo excluye (ruling T3)
        Assert.Contains("componente_excluido_global", await Codigo409(await Reconocer(m.Calcula, m.Persona, excluido.Id, "2026-06-01")));
        await ReconocerOk(m.Calcula, m.Persona, (await PlusListo(m, global: true)).Id);
    }

    [Fact]
    public async Task Aprobar_perfil_global_con_componentes_excluidos_vigentes_da_409()
    {
        var m = await Armar("cp-perf");
        var excluido = await PlusListo(m, global: false);
        var comp = await Aprobado(m, excluido.Id, "2027-01-01");

        var (perfil, en) = await Perfil(m, "Global", "2027-03-01");
        Assert.Contains("componentes_excluidos", await Codigo409(await Resolver(m.Revisa, "perfil", perfil, en, "aprobar")));
        await Fila(m.Revisa, "perfil", perfil); // sigue pendiente en la bandeja

        // cerrado el componente antes del inicio del global, el perfil se aprueba
        await Json(await Cerrar(m.Calcula, comp.Id, "2027-02-01"));
        await Json(await Resolver(m.Revisa, "perfil", perfil, en, "aprobar"), HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Orden_inverso_perfil_global_aprobado_despues_bloquea_aprobar_el_componente()
    {
        var m = await Armar("cp-orden");
        var excluido = await PlusListo(m, global: false);
        var c = await ReconocerOk(m.Calcula, m.Persona, excluido.Id, "2027-01-01");
        await PerfilAprobado(m, "Global", "2027-03-01"); // sin componentes aprobados todavia: pasa
        Assert.Contains("componente_excluido_global", await Codigo409(await Aprobar(m.Revisa, c)));
        Assert.Equal("Propuesto", Assert.Single(await Listar(m.Ver, m.Persona)).Estado);
    }

    // ---------------------------------------------------------------- vigencias

    [Fact]
    public async Task Aprobar_componente_no_cierra_otros_componentes_ni_el_perfil()
    {
        var m = await Armar("cp-nocierra");
        await PerfilAprobado(m, "Compuesto", "2027-01-01");
        var a = await Aprobado(m, (await PlusListo(m)).Id, "2027-01-01");
        var b = await Aprobado(m, (await PlusListo(m)).Id, "2027-06-01");

        var lista = await Listar(m.Ver, m.Persona);
        Assert.All(lista, x => Assert.Equal(("Aprobado", (DateOnly?)null), (x.Estado, x.VigenteHasta)));
        Assert.Equal(new[] { a.Id, b.Id }.Order(), lista.Select(x => x.Id).Order());
        var perfiles = (await Json(await m.Ver.GetAsync($"/planillas/personas/{m.Persona}"))).GetProperty("perfiles").EnumerateArray().ToList();
        Assert.Equal(JsonValueKind.Null, Assert.Single(perfiles).GetProperty("vigenteHasta").ValueKind);
    }

    [Fact]
    public async Task Dos_componentes_aprobados_del_mismo_plus_no_se_traslapan()
    {
        var m = await Armar("cp-trasl");
        var plus = await PlusListo(m);
        var a = await Aprobado(m, plus.Id, "2027-01-01");
        var b = await ReconocerOk(m.Calcula, m.Persona, plus.Id, "2027-06-01");
        var choque = await Aprobar(m.Revisa, b);
        Assert.Equal(HttpStatusCode.Conflict, choque.StatusCode);
        Assert.Equal("componente_traslapado", (await choque.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());
        Assert.Equal(("Propuesto", (DateOnly?)null), (await Listar(m.Ver, m.Persona)).Where(x => x.Id != a.Id).Select(x => (x.Estado, x.VigenteHasta)).Single());
        Assert.Null((await Listar(m.Ver, m.Persona)).Single(x => x.Id == a.Id).VigenteHasta);

        await Json(await Cerrar(m.Calcula, a.Id, "2027-06-01"));
        await Json(await Aprobar(m.Revisa, b), HttpStatusCode.NoContent);
    }

    // ---------------------------------------------------------------- anualidades del expediente (Inc 40)

    private static object Anualidad(int primero, int cantidad, string rige) => new { origen = "Institucion", primerAnio = primero, cantidad, rige, resolucion = "TH-" + primero };

    private static async Task<string> RegistrarYAprobar(Mundo m, HttpClient registra, HttpClient aprueba, object a)
    {
        var id = (await Json(await registra.PostAsJsonAsync($"/personas/{m.Persona}/anualidades", a), HttpStatusCode.Created)).GetProperty("id").GetInt64();
        return (await Json(await aprueba.PostAsJsonAsync($"/personas/{m.Persona}/anualidades/{id}/aprobar", new { }))).GetProperty("situacion").GetString()!;
    }

    private static async Task<string> Situacion(Mundo m, HttpClient c) =>
        (await Json(await c.GetAsync($"/personas/{m.Persona}/anualidades/pago"))).GetProperty("situacion").GetString()!;

    [Fact]
    public async Task Anualidad_aprobada_llega_a_planilla_y_el_nuevo_total_sustituye_al_anterior()
    {
        var m = await Armar("cp-anual");
        var th = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "th@cp-anual.test", null, ("expediente", "ver"), ("personas", "ver.todas"), ("anualidades", "gestionar")), m.Inst);
        var ap = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "ap@cp-anual.test", null, ("expediente", "ver"), ("personas", "ver.todas"), ("anualidades", "aprobar")), m.Inst);

        // Sin plus de anios configurado: se aprueba igual y queda dicho por que no se paga.
        Assert.Equal("SinPlus", await RegistrarYAprobar(m, th, ap, Anualidad(1, 2, "2022-01-01")));
        var plus = await PlusListo(m);
        Assert.Equal("PorEnviar", await Situacion(m, th));
        Assert.Equal(HttpStatusCode.Forbidden, (await th.PostAsync($"/personas/{m.Persona}/anualidades/pago", null)).StatusCode);
        Assert.Equal("PorRevisar", (await Json(await ap.PostAsync($"/personas/{m.Persona}/anualidades/pago", null))).GetProperty("situacion").GetString());
        await Json(await ap.PostAsync($"/personas/{m.Persona}/anualidades/pago", null)); // repetir no duplica
        var a = Assert.Single(await Listar(m.Ver, m.Persona));
        Assert.Equal((plus.Id, "2.00", (string?)null, new DateOnly(2022, 1, 1), "Propuesto"), (a.PlusId, a.Cantidad, a.Monto, a.VigenteDesde, a.Estado));
        await Json(await Aprobar(m.Revisa, a), HttpStatusCode.NoContent);
        Assert.Equal("AlDia", await Situacion(m, ap));

        // Un anio mas: el nuevo total entra al aprobarse y cierra el anterior el mismo dia.
        Assert.Equal("PorRevisar", await RegistrarYAprobar(m, th, ap, Anualidad(3, 1, "2023-02-01")));
        var b = (await Listar(m.Ver, m.Persona)).Single(x => x.Estado == "Propuesto");
        await Json(await Aprobar(m.Revisa, b), HttpStatusCode.NoContent);
        var lista = await Listar(m.Ver, m.Persona);
        Assert.Equal(new DateOnly(2023, 2, 1), lista.Single(x => x.Id == a.Id).VigenteHasta);
        Assert.Equal(("3.00", (DateOnly?)null), (lista.Single(x => x.Id == b.Id).Cantidad, lista.Single(x => x.Id == b.Id).VigenteHasta));

        // Dos pluses de anios: no se adivina cual paga.
        await PlusListo(m);
        Assert.Equal("VariosPluses", await RegistrarYAprobar(m, th, ap, Anualidad(4, 1, "2024-02-01")));
    }

    [Fact]
    public async Task Nadie_resuelve_su_propio_plus_tampoco_en_la_bd()
    {
        var m = await Armar("cp-propio");
        var plus = await PlusListo(m);
        // lo propuso quien revisa
        var suyo = await ReconocerOk(m.Revisa, m.Persona, plus.Id);
        Assert.NotEqual(JsonValueKind.Null, (await Fila(m.Revisa, "componente", suyo.Id)).GetProperty("impedimento").ValueKind);
        var r403 = await Aprobar(m.Revisa, suyo);
        Assert.Equal(HttpStatusCode.Forbidden, r403.StatusCode);
        Assert.Equal("misma_persona", (await r403.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("codigo").GetString());
        // es sobre los datos de quien revisa
        var propio = await ReconocerOk(m.Calcula, m.PersonaRevisa, plus.Id);
        Assert.NotEqual(JsonValueKind.Null, (await Fila(m.Revisa, "componente", propio.Id)).GetProperty("impedimento").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m.Revisa, propio)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Resolver(m.Revisa, "componente", propio.Id, propio.PropuestoEn, "rechazar", "no")).StatusCode);

        Assert.Equal("23514", await EnBd(m.Inst,
            "UPDATE planilla.componente_persona SET estado = 'Aprobado', resuelto_por = @u, resuelto_en = now() WHERE id = @id",
            ("u", m.UsuarioRevisa), ("id", propio.Id)));
        Assert.Equal("23514", await EnBd(m.Inst,
            "UPDATE planilla.componente_persona SET estado = 'Aprobado', resuelto_por = propuesto_por, resuelto_en = now() WHERE id = @id",
            ("id", suyo.Id)));
        Assert.All(await Listar(m.Ver, m.Persona), x => Assert.Equal("Propuesto", x.Estado));
    }

    [Fact]
    public async Task Cerrar_fija_vigente_hasta_y_no_borra()
    {
        var m = await Armar("cp-cierra");
        var c = await Aprobado(m, (await PlusListo(m)).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await Cerrar(m.Ver, c.Id, "2027-12-31")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Cerrar(m.Calcula, c.Id, "2027-01-01")).StatusCode); // no posterior al inicio
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Calcula.PostAsJsonAsync($"/planillas/componentes/{c.Id}/cerrar", new { })).StatusCode);
        await Json(await Cerrar(m.Calcula, c.Id, "2027-12-31"));
        var leido = Assert.Single(await Listar(m.Ver, m.Persona));
        Assert.Equal((new DateOnly(2027, 12, 31), "Aprobado"), (leido.VigenteHasta, leido.Estado));

        Assert.Contains("componente_no_cerrable", await Codigo409(await Cerrar(m.Calcula, c.Id, "2028-01-31"))); // ya cerrado
        var p = await ReconocerOk(m.Calcula, m.Persona, (await PlusListo(m)).Id);
        Assert.Contains("componente_no_cerrable", await Codigo409(await Cerrar(m.Calcula, p.Id, "2027-12-31"))); // no aprobado

        Assert.Equal("42501", await EnBd(m.Inst, "DELETE FROM planilla.componente_persona WHERE id = @id", ("id", c.Id)));
        Assert.Equal("23514", await EnBd(m.Inst, "UPDATE planilla.componente_persona SET cantidad = 99 WHERE id = @id", ("id", c.Id)));
    }

    [Fact]
    public async Task Bitacora_de_componentes_no_lleva_cantidad_ni_monto()
    {
        var m = await Armar("cp-bit");
        var a = await ReconocerOk(m.Calcula, m.Persona, (await PlusListo(m)).Id, cantidad: "7.25", monto: "98765.43");
        await Json(await Aprobar(m.Revisa, a), HttpStatusCode.NoContent);
        await Json(await Cerrar(m.Calcula, a.Id, "2027-09-01"));
        var b = await ReconocerOk(m.Calcula, m.Persona, (await PlusListo(m)).Id, cantidad: "7.25", monto: "98765.43");
        await Json(await Resolver(m.Revisa, "componente", b.Id, b.PropuestoEn, "rechazar", "Duplicado"), HttpStatusCode.NoContent);

        await using var db = m.D.Admin();
        var filas = await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == m.Inst && x.Accion.StartsWith("planilla_componente_")).ToListAsync();
        Assert.Equal(new[] { "planilla_componente_aprobada", "planilla_componente_cerrada", "planilla_componente_propuesta", "planilla_componente_rechazada" },
            filas.Select(x => x.Accion).Distinct().Order());
        Assert.All(filas, x =>
        {
            Assert.Equal(("persona_planilla", m.Persona.ToString()), (x.Entidad, x.EntidadId));
            var texto = (x.ValorAnterior ?? "") + (x.ValorNuevo ?? "");
            Assert.DoesNotContain("7.25", texto);
            Assert.DoesNotContain("98765", texto);
        });
    }

    // ---------------------------------------------------------------- aislamiento y compuerta

    [Fact]
    public async Task Componente_de_otra_institucion_da_404()
    {
        var m = await Armar("cp-aislaA");
        var otra = await Armar("cp-aislaB");
        var plusAjeno = await PlusListo(otra);
        var plus = await PlusListo(m);
        Assert.Equal(HttpStatusCode.NotFound, (await Reconocer(m.Calcula, otra.Persona, plus.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.Ver.GetAsync($"/planillas/personas/{otra.Persona}/componentes")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Reconocer(m.Calcula, m.Persona, plusAjeno.Id)).StatusCode);

        var ajeno = await ReconocerOk(otra.Calcula, otra.Persona, plusAjeno.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await Aprobar(m.Revisa, ajeno)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Resolver(m.Revisa, "componente", ajeno.Id, ajeno.PropuestoEn, "rechazar", "x")).StatusCode);
        Assert.DoesNotContain((await Json(await m.Revisa.GetAsync("/planillas/revision"))).EnumerateArray(),
            x => x.GetProperty("tipo").GetString() == "componente" && x.GetProperty("id").GetInt64() == ajeno.Id);
        await Json(await Aprobar(otra.Revisa, ajeno), HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.NotFound, (await Cerrar(m.Calcula, ajeno.Id, "2028-01-01")).StatusCode);
        Assert.Equal("0", await EnBd(m.Inst, "SELECT count(*) FROM planilla.componente_persona WHERE id = @id", ("id", ajeno.Id)));
    }

    [Fact]
    public async Task Admin_sin_permiso_reservado_recibe_403()
    {
        var m = await Armar("cp-admin");
        var plus = await PlusListo(m);
        var c = await ReconocerOk(m.Calcula, m.Persona, plus.Id);
        var admin = m.D.Cliente(await m.D.Usuario(m.Inst, "adm@cp-admin.test", admin: true), m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync($"/planillas/personas/{m.Persona}/componentes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Reconocer(admin, m.Persona, plus.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(admin, c)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Cerrar(admin, c.Id, "2028-01-01")).StatusCode);
    }
}
