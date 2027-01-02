using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 35 Task 5: rebajas de la persona a mano. Proponer con planilla.calcular, aprobar otra persona con planilla.revisar, cerrar la
/// vigencia (nada se edita), reglas que la BD no impone (referencia, parte embargable, saldo) y clase de rebaja en el alta del concepto.
/// </summary>
public class RebajosApiTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed record RebajoDto(long Id, long ConceptoId, string CodigoConcepto, string? Clase, string Forma, string? Monto, string? Tasa, string? SaldoInicial,
        string BeneficiarioNombre, string? Referencia, DateOnly VigenteDesde, DateOnly? VigenteHasta, string Estado, long PropuestoPor, DateTimeOffset PropuestoEn, long? LoteId);

    internal sealed record Mundo(DatosTenant D, long Inst, string Cod, long Persona, long PersonaRevisa, long UsuarioCalcula, long UsuarioRevisa,
        HttpClient Calcula, HttpClient Revisa, HttpClient Configura, HttpClient Ver, HttpClient SoloCalcular);

    internal static string Codigo(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    internal static async Task<long> CrearPersona(DatosTenant d, long inst, string num)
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

    internal static async Task<Mundo> Armar(PostgresFixture pg, string cod)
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
        var soloCalcular = await d.UsuarioPlanilla(inst, $"s@{cod}.test", "calcular");
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_id = {0} WHERE id = {1}; UPDATE usuario SET persona_confirmada_id = persona_id WHERE id = {1}",
                p3, revisa);
        return new Mundo(d, inst, cod, p1, p3, calcula, revisa, d.Cliente(calcula, inst), d.Cliente(revisa, inst), d.Cliente(configura, inst), d.Cliente(ver, inst),
            d.Cliente(soloCalcular, inst));
    }

    internal static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        var t = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode} {t}");
        return t.Length == 0 ? default : JsonDocument.Parse(t).RootElement.Clone();
    }

    internal static Dictionary<string, object?> AltaConcepto(string codigo, string naturaleza, string? clase) => new()
    {
        ["codigo"] = codigo, ["nombre"] = "Concepto " + codigo, ["naturaleza"] = naturaleza, ["claseRebajo"] = clase, ["cotiza"] = false, ["gravaRenta"] = false,
        ["sumaAguinaldo"] = false, ["sumaSalarioEscolar"] = false, ["permiteSalarioGlobal"] = true, ["tipoCalculo"] = "MontoMensual", ["orden"] = 50,
        ["norma"] = "Norma de prueba", ["vigenteDesde"] = "2020-01-01",
    };

    /// <summary>Concepto creado por la API; devuelve (id, codigo).</summary>
    internal static async Task<(long Id, string Codigo)> ConceptoDe(Mundo m, string naturaleza, string? clase, bool aprobar = true)
    {
        var cod = Codigo("CO");
        var r = await m.Configura.PostAsJsonAsync("/planillas/conceptos", AltaConcepto(cod, naturaleza, clase));
        var j = await Json(r, HttpStatusCode.Created);
        // La rebaja exige una version aprobada del concepto: otra persona la aprueba.
        if (aprobar)
            await Json(await m.Revisa.PostAsync($"/planillas/conceptos/versiones/{j.GetProperty("versiones")[0].GetProperty("id").GetInt64()}/aprobar", null));
        return (j.GetProperty("id").GetInt64(), cod);
    }

    private static Task<HttpResponseMessage> Proponer(HttpClient c, long persona, long concepto, string forma = "MontoFijo", string? monto = "100000.00", string? tasa = null,
        string? saldo = null, string? referencia = "EXP-2027-1", string desde = "2027-01-01") =>
        c.PostAsJsonAsync($"/planillas/personas/{persona}/rebajos", new
        {
            conceptoId = concepto, forma, monto, tasa, saldoInicial = saldo, beneficiarioNombre = "Beneficiario", beneficiarioIdentificacion = "1-1111-1111",
            referencia, recibidoEn = "2027-01-01", respaldo = "Oficio 15-2027", vigenteDesde = desde,
        });

    private static async Task<RebajoDto> ProponerOk(HttpClient c, long persona, long concepto, string forma = "MontoFijo", string? monto = "100000.00", string? tasa = null) =>
        (await Json(await Proponer(c, persona, concepto, forma, monto, tasa), HttpStatusCode.Created)).Deserialize<RebajoDto>(Web)!;

    private static async Task<List<RebajoDto>> Listar(HttpClient c, long persona) =>
        (await c.GetFromJsonAsync<List<RebajoDto>>($"/planillas/personas/{persona}/rebajos", Web))!;

    private static async Task<DateTimeOffset> PropuestoEnBd(HttpClient revisa, long id) =>
        (await Json(await revisa.GetAsync("/planillas/revision"))).EnumerateArray()
            .Single(x => x.GetProperty("tipo").GetString() == "rebajo" && x.GetProperty("id").GetInt64() == id).GetProperty("propuestoEn").GetDateTimeOffset();

    private static async Task<HttpResponseMessage> Resolver(HttpClient c, HttpClient lector, RebajoDto x, string accion, string? motivo = null) =>
        await c.PostAsJsonAsync($"/planillas/revision/rebajo/{x.Id}/{accion}", new { propuestoEn = await PropuestoEnBd(lector, x.Id), motivo });

    [Fact]
    public async Task Proponer_rebajo_y_aprobar_otra_persona()
    {
        var m = await Armar(pg, "rb-ok");
        var (concepto, _) = await ConceptoDe(m, "Rebajo", "PensionAlimentaria");
        var x = await ProponerOk(m.Calcula, m.Persona, concepto);
        Assert.Equal("Propuesto", x.Estado);
        Assert.Equal("PensionAlimentaria", x.Clase);

        // Quien propone (aunque tambien pueda revisar) no aprueba lo propio.
        var propia = await ProponerOk(m.Revisa, m.Persona, concepto);
        var r = await Resolver(m.Revisa, m.Revisa, propia, "aprobar");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("misma_persona", await r.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await Resolver(m.Revisa, m.Revisa, x, "aprobar")).StatusCode);
        Assert.Equal("Aprobado", (await Listar(m.Ver, m.Persona)).Single(a => a.Id == x.Id).Estado);
    }

    [Fact]
    public async Task Pension_sin_referencia_y_concepto_que_no_es_rebajo()
    {
        var m = await Armar(pg, "rb-ref");
        var (pension, _) = await ConceptoDe(m, "Rebajo", "PensionAlimentaria");
        var (embargo, _) = await ConceptoDe(m, "Rebajo", "Embargo");
        var (voluntario, _) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var (pago, _) = await ConceptoDe(m, "Pago", null);

        foreach (var c in new[] { pension, embargo })
        {
            var r = await Proponer(m.Calcula, m.Persona, c, referencia: null);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains("referencia_requerida", await r.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.Created, (await Proponer(m.Calcula, m.Persona, voluntario, referencia: null)).StatusCode);

        var np = await Proponer(m.Calcula, m.Persona, pago);
        Assert.Equal(HttpStatusCode.BadRequest, np.StatusCode);
        Assert.Contains("concepto_no_rebajo", await np.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await Proponer(m.Calcula, m.Persona, 999999999)).StatusCode);
    }

    [Fact]
    public async Task Forma_y_saldo_segun_la_clase()
    {
        var m = await Armar(pg, "rb-forma");
        var (embargo, _) = await ConceptoDe(m, "Rebajo", "Embargo");
        var (voluntario, _) = await ConceptoDe(m, "Rebajo", "Voluntario");

        // ParteEmbargable solo en embargos, y exige saldo inicial sin monto ni tasa.
        var r = await Proponer(m.Calcula, m.Persona, voluntario, "ParteEmbargable", null, null, "500000.00");
        Assert.Contains("forma_invalida", await r.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Created, (await Proponer(m.Calcula, m.Persona, embargo, "ParteEmbargable", null, null, "500000.00")).StatusCode);
        Assert.Contains("monto_invalido", await (await Proponer(m.Calcula, m.Persona, embargo, "ParteEmbargable", null, null, null)).Content.ReadAsStringAsync());
        // El saldo inicial es opcional con monto fijo y con porcentaje.
        Assert.Equal(HttpStatusCode.Created, (await Proponer(m.Calcula, m.Persona, voluntario, "MontoFijo", "1000.00", null, "5000.00")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Proponer(m.Calcula, m.Persona, voluntario, "Porcentaje", null, "0.10", "5000.00")).StatusCode);
        // Tasa fuera de rango, monto con la forma equivocada.
        Assert.Equal(HttpStatusCode.BadRequest, (await Proponer(m.Calcula, m.Persona, voluntario, "Porcentaje", null, "1.5")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Proponer(m.Calcula, m.Persona, voluntario, "Porcentaje", "100.00", "0.10")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Proponer(m.Calcula, m.Persona, voluntario, "Porcentaje", null, "0.10")).StatusCode);
    }

    [Fact]
    public async Task Cerrar_vigencia_y_sin_edicion()
    {
        var m = await Armar(pg, "rb-cierre");
        var (concepto, _) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var x = await ProponerOk(m.Calcula, m.Persona, concepto);
        // Propuesta: todavia no se cierra.
        Assert.Equal(HttpStatusCode.Conflict, (await m.Calcula.PostAsJsonAsync($"/planillas/rebajos/{x.Id}/cerrar", new { hasta = "2027-06-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Resolver(m.Revisa, m.Revisa, x, "aprobar")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await m.Calcula.PostAsJsonAsync($"/planillas/rebajos/{x.Id}/cerrar", new { hasta = "2027-01-01" })).StatusCode);
        var cerrada = (await Json(await m.Calcula.PostAsJsonAsync($"/planillas/rebajos/{x.Id}/cerrar", new { hasta = "2027-06-01" }))).Deserialize<RebajoDto>(Web)!;
        Assert.Equal(new DateOnly(2027, 6, 1), cerrada.VigenteHasta);
        Assert.Equal(HttpStatusCode.Conflict, (await m.Calcula.PostAsJsonAsync($"/planillas/rebajos/{x.Id}/cerrar", new { hasta = "2027-07-01" })).StatusCode);

        // No hay otra forma de cambiarla.
        var put = await m.Calcula.PutAsJsonAsync($"/planillas/rebajos/{x.Id}", new { monto = "1.00" });
        Assert.Contains(put.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
    }

    [Fact]
    public async Task Nadie_cierra_una_rebaja_sobre_su_propio_salario()
    {
        var m = await Armar(pg, "rb-propio");
        var (concepto, _) = await ConceptoDe(m, "Rebajo", "Embargo");
        var x = await ProponerOk(m.Calcula, m.Persona, concepto);
        Assert.Equal(HttpStatusCode.NoContent, (await Resolver(m.Revisa, m.Revisa, x, "aprobar")).StatusCode);
        // Quien tiene planilla.calcular resulta ser la persona embargada.
        await using (var db = m.D.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_id = {0} WHERE id = {1}; UPDATE usuario SET persona_confirmada_id = persona_id WHERE id = {1}",
                m.Persona, m.UsuarioCalcula);
        var r = await m.Calcula.PostAsJsonAsync($"/planillas/rebajos/{x.Id}/cerrar", new { hasta = "2099-01-01" });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("datos_propios", await r.Content.ReadAsStringAsync());
        Assert.Null((await Listar(m.Ver, m.Persona)).Single().VigenteHasta);
        // Otra persona con calcular si la cierra (a futuro).
        Assert.Equal(HttpStatusCode.OK, (await m.Revisa.PostAsJsonAsync($"/planillas/rebajos/{x.Id}/cerrar", new { hasta = "2099-01-01" })).StatusCode);
    }

    [Theory]
    [InlineData("PensionAlimentaria")]
    [InlineData("Embargo")]
    public async Task Pension_y_embargo_no_se_cierran_con_fecha_pasada(string clase)
    {
        var m = await Armar(pg, "rb-retro-" + clase[..3].ToLowerInvariant());
        var (concepto, _) = await ConceptoDe(m, "Rebajo", clase);
        var x = await ProponerOk(m.Calcula, m.Persona, concepto);
        Assert.Equal(HttpStatusCode.NoContent, (await Resolver(m.Revisa, m.Revisa, x, "aprobar")).StatusCode);
        // Una rebaja que rige desde 2021: cerrarla en 2022 (posterior al inicio pero anterior a hoy) seria retroactivo.
        var y = (await Json(await Proponer(m.Calcula, m.Persona, concepto, desde: "2021-01-01"), HttpStatusCode.Created)).Deserialize<RebajoDto>(Web)!;
        Assert.Equal(HttpStatusCode.NoContent, (await Resolver(m.Revisa, m.Revisa, y, "aprobar")).StatusCode);
        var r = await m.Calcula.PostAsJsonAsync($"/planillas/rebajos/{y.Id}/cerrar", new { hasta = "2022-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("cierre_retroactivo", await r.Content.ReadAsStringAsync());
        // A futuro si se cierra.
        Assert.Equal(HttpStatusCode.OK, (await m.Calcula.PostAsJsonAsync($"/planillas/rebajos/{x.Id}/cerrar", new { hasta = "2099-01-01" })).StatusCode);
    }

    [Fact]
    public async Task Voluntaria_si_se_cierra_con_fecha_pasada()
    {
        var m = await Armar(pg, "rb-retro-vol");
        var (concepto, _) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var y = (await Json(await Proponer(m.Calcula, m.Persona, concepto, desde: "2021-01-01"), HttpStatusCode.Created)).Deserialize<RebajoDto>(Web)!;
        Assert.Equal(HttpStatusCode.NoContent, (await Resolver(m.Revisa, m.Revisa, y, "aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Calcula.PostAsJsonAsync($"/planillas/rebajos/{y.Id}/cerrar", new { hasta = "2022-01-01" })).StatusCode);
    }

    [Fact]
    public async Task Permisos_y_aislamiento()
    {
        var m = await Armar(pg, "rb-perm");
        var otro = await Armar(pg, "rb-perm2");
        var (concepto, _) = await ConceptoDe(m, "Rebajo", "Voluntario");
        // Sin calcular no propone; sin ver no lista; otra institucion no ve a la persona.
        Assert.Equal(HttpStatusCode.Forbidden, (await Proponer(m.Ver, m.Persona, concepto)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.SoloCalcular.GetAsync($"/planillas/personas/{m.Persona}/rebajos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Proponer(otro.Calcula, m.Persona, concepto)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.Ver.GetAsync($"/planillas/personas/{m.Persona}/rebajos")).StatusCode);
        // Un concepto de otra institucion no sirve.
        Assert.Equal(HttpStatusCode.BadRequest, (await Proponer(otro.Calcula, otro.Persona, concepto)).StatusCode);
    }

    [Fact]
    public async Task Concepto_sin_version_aprobada_no_sirve()
    {
        var m = await Armar(pg, "rb-ver");
        var (sinAprobar, _) = await ConceptoDe(m, "Rebajo", "Voluntario", aprobar: false);
        var r = await Proponer(m.Calcula, m.Persona, sinAprobar);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Contains("concepto_sin_version_aprobada", await r.Content.ReadAsStringAsync());
        // Aprobado, pero con la rebaja iniciando antes de que rija la version (vigente desde 2020).
        var (ok, _) = await ConceptoDe(m, "Rebajo", "Voluntario");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Proponer(m.Calcula, m.Persona, ok, desde: "2019-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Proponer(m.Calcula, m.Persona, ok)).StatusCode);
    }

    [Fact]
    public async Task Rebajo_de_lote_no_se_resuelve_suelto()
    {
        var m = await Armar(pg, "rb-lote");
        var (_, cod) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var csv = System.Text.Encoding.UTF8.GetBytes("identificacion;concepto;forma;monto;tasa;saldo_inicial;beneficiario_nombre;beneficiario_identificacion;referencia;recibido_en;vigente_desde;vigente_hasta\r\n"
            + $"{m.Cod}-1;{cod};MontoFijo;1000.00;;;Ben;1-1;;2027-01-01;2027-01-01;\r\n");
        var form = new MultipartFormDataContent { { new ByteArrayContent(csv), "archivo", "l.csv" } };
        await Json(await m.Calcula.PostAsync("/planillas/rebajos/lotes", form), HttpStatusCode.Created);
        var x = (await Listar(m.Ver, m.Persona)).Single();
        Assert.NotNull(x.LoteId);
        foreach (var accion in new[] { "aprobar", "rechazar" })
        {
            var r = await m.Revisa.PostAsJsonAsync($"/planillas/revision/rebajo/{x.Id}/{accion}", new { propuestoEn = x.PropuestoEn, motivo = "no" });
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Contains("rebajo_de_lote", await r.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Alta_de_concepto_rebajo_exige_clase()
    {
        var m = await Armar(pg, "rb-clase");
        var sin = await m.Configura.PostAsJsonAsync("/planillas/conceptos", AltaConcepto(Codigo("RB"), "Rebajo", null));
        Assert.Equal(HttpStatusCode.BadRequest, sin.StatusCode);
        Assert.Contains("clase_rebajo_requerida", await sin.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Configura.PostAsJsonAsync("/planillas/conceptos", AltaConcepto(Codigo("RB"), "Rebajo", "Otra"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Configura.PostAsJsonAsync("/planillas/conceptos", AltaConcepto(Codigo("PG"), "Pago", "Embargo"))).StatusCode);
        var ok = await Json(await m.Configura.PostAsJsonAsync("/planillas/conceptos", AltaConcepto(Codigo("RB"), "Rebajo", "Embargo")), HttpStatusCode.Created);
        Assert.Equal("Embargo", ok.GetProperty("claseRebajo").GetString());
    }
}
