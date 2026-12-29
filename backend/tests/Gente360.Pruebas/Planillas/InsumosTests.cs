using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Pruebas.Integracion;
using Gente360.Pruebas.Unidad;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 33.1: calendario de pagos, esquema salarial, cuenta de pago y creditos fiscales. Nada rige sin otra persona, nadie
/// resuelve lo propio (tampoco por la BD) y el IBAN nunca sale completo.
/// </summary>
public class InsumosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Mundo(DatosTenant D, long Inst, long Persona, long OtraPersona, long UsuarioTitular, long UsuarioRevisa,
        HttpClient Titular, HttpClient Otra, HttpClient Calcula, HttpClient Revisa, HttpClient Configura, HttpClient Ver);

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

    /// <summary>Usuario con planilla.* confirmada; ligado a una persona si se indica.</summary>
    private static async Task<long> UsuarioPlanilla(DatosTenant d, long inst, string correo, long? persona, params string[] acciones)
    {
        var id = await d.UsuarioPlanilla(inst, correo, acciones);
        if (persona is null) return id;
        await using var db = d.Admin();
        await db.Usuarios.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PersonaId, persona));
        return id;
    }

    private async Task<Mundo> Armar(string cod)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(cod);
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
        var p1 = await CrearPersona(d, inst, cod + "-1");
        var p2 = await CrearPersona(d, inst, cod + "-2");
        var p3 = await CrearPersona(d, inst, cod + "-3");
        var titular = await d.UsuarioPoblacion(inst, $"t@{cod}.test", p1);
        var otra = await d.UsuarioPoblacion(inst, $"o@{cod}.test", p2);
        var revisa = await UsuarioPlanilla(d, inst, $"r@{cod}.test", p3, "ver", "revisar", "calcular");
        var calcula = await UsuarioPlanilla(d, inst, $"c@{cod}.test", null, "ver", "calcular");
        var configura = await UsuarioPlanilla(d, inst, $"g@{cod}.test", null, "ver", "configurar");
        var ver = await UsuarioPlanilla(d, inst, $"v@{cod}.test", null, "ver");
        // R11 (Inc 33.2): toda cuenta nace sin vinculo confirmado; aqui se confirma como lo haria una custodia (no toca
        // persona_id, debe_cambiar_clave ni activo, asi que el trigger no lo anula).
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_confirmada_id = persona_id WHERE id = ANY({0})",
                new[] { titular, otra, revisa });
        // Responsable de los creditos: la persona que revisa en estas pruebas.
        await Json(await d.Cliente(configura, inst).PutAsJsonAsync("/planillas/configuracion", new { responsableCreditosId = revisa }));
        return new Mundo(d, inst, p1, p2, titular, revisa, d.Cliente(titular, inst), d.Cliente(otra, inst), d.Cliente(calcula, inst),
            d.Cliente(revisa, inst), d.Cliente(configura, inst), d.Cliente(ver, inst));
    }

    private static async Task Dependiente(Mundo m, long persona, params (string Id, string Nombre, string Parentesco)[] deps)
    {
        await using var db = m.D.Admin();
        await new DependienteFamiliarRepositorio(db).ReemplazarConjuntoAsync(m.Inst, persona, deps.Select(x => new DependienteFamiliar
        {
            InstitucionId = m.Inst, PersonaId = persona, Nombre = x.Nombre, TipoIdentificacion = "Cedula", NumeroIdentificacion = x.Id, Parentesco = x.Parentesco,
        }).ToList(), 1);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        var t = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode} {t}");
        return t.Length == 0 ? default : JsonDocument.Parse(t).RootElement.Clone();
    }

    private static async Task<JsonElement> Leer(HttpClient c, string url) => await Json(await c.GetAsync(url));

    private const string Mi = "/planillas/mi-planilla";

    private static Task<HttpResponseMessage> Cuenta(HttpClient c, string iban) => c.PostAprobarJsonAsync(Mi + "/cuenta", new { iban, respaldo = "Certificacion bancaria 1" });

    private static async Task<JsonElement> Pendiente(HttpClient revisa, string tipo) =>
        (await Leer(revisa, "/planillas/revision")).EnumerateArray().Single(x => x.GetProperty("tipo").GetString() == tipo);

    private static Task<HttpResponseMessage> Resolver(HttpClient c, JsonElement f, string accion, string? iban = null, string? motivo = null) =>
        c.PostAsJsonAsync($"/planillas/revision/{f.GetProperty("tipo").GetString()}/{f.GetProperty("id").GetInt64()}/{accion}",
            new { propuestoEn = f.GetProperty("propuestoEn").GetString(), iban, motivo });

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

    // ---------------------------------------------------------------- calendario

    [Fact]
    public async Task Calendario_se_genera_por_anio_continua_y_no_se_repite()
    {
        var m = await Armar("ins-cal");
        var anio = DateTime.UtcNow.Year;
        object Pedido(int a, DateOnly? inicio = null) => new { anio = a, inicio, diasPagoAntes = 2, diasCorteAntes = 5 };

        Assert.Equal(HttpStatusCode.Conflict, (await m.Configura.PostAsJsonAsync("/planillas/periodos/generar", Pedido(anio))).StatusCode); // sin frecuencia
        await Json(await m.Configura.PutAsJsonAsync("/planillas/configuracion", new { frecuenciaPago = "Quincenal" }));
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Ver.PostAsJsonAsync("/planillas/periodos/generar", Pedido(anio))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Configura.PostAsJsonAsync("/planillas/periodos/generar", new { anio })).StatusCode);

        var lista = (await Json(await m.Configura.PostAsJsonAsync("/planillas/periodos/generar", Pedido(anio)))).EnumerateArray().ToList();
        Assert.Equal(24, lista.Count);
        Assert.Equal(Enumerable.Range(1, 24), lista.Select(x => x.GetProperty("numero").GetInt32()));

        Assert.Equal(HttpStatusCode.Conflict, (await m.Configura.PostAsJsonAsync("/planillas/periodos/generar", Pedido(anio))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await m.Configura.PostAsJsonAsync("/planillas/periodos/generar", Pedido(anio + 2))).StatusCode); // falta el intermedio
        await Json(await m.Configura.PostAsJsonAsync("/planillas/periodos/generar", Pedido(anio + 1)));
        Assert.Equal(48, (await Leer(m.Ver, "/planillas/periodos")).GetArrayLength());
        Assert.Equal(24, (await Leer(m.Ver, $"/planillas/periodos?anio={anio + 1}")).GetArrayLength());
    }

    [Fact]
    public async Task Periodo_solo_admite_cambiar_corte_y_pago()
    {
        var m = await Armar("ins-aju");
        var otro = await Armar("ins-aju-b");
        await Json(await m.Configura.PutAsJsonAsync("/planillas/configuracion", new { frecuenciaPago = "Mensual" }));
        var anio = DateTime.UtcNow.Year;
        var p = (await Json(await m.Configura.PostAsJsonAsync("/planillas/periodos/generar", new { anio, diasPagoAntes = 0, diasCorteAntes = 3 })))[0];
        var id = p.GetProperty("id").GetInt64();
        var url = $"/planillas/periodos/{id}";

        await Json(await m.Configura.PutAsJsonAsync(url, new { corteNovedades = $"{anio}-01-20", fechaPago = $"{anio}-01-28" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Configura.PutAsJsonAsync(url, new { corteNovedades = $"{anio}-01-29" })).StatusCode); // despues del pago
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Configura.PutAsJsonAsync(url, new { corteNovedades = $"{anio - 1}-12-31" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Ver.PutAsJsonAsync(url, new { fechaPago = $"{anio}-01-28" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.Configura.PutAsJsonAsync(url, new { fechaPago = $"{anio}-01-28" })).StatusCode);

        // BD: ni mover fechas, ni dejar huecos, ni borrar.
        Assert.Equal("23514", await EnBd(m.Inst, "UPDATE planilla.periodo_pago SET hasta = hasta - 1 WHERE id = @id", ("id", id)));
        Assert.Equal("23514", await EnBd(m.Inst,
            "INSERT INTO planilla.periodo_pago (institucion_id, anio, numero, frecuencia, desde, hasta, corte_novedades, fecha_pago, estado, creado_por, creado_en) VALUES (@i, @a, 1, 'Mensual', make_date(@a, 1, 2), make_date(@a, 1, 31), make_date(@a, 1, 20), make_date(@a, 1, 30), 'Abierto', 1, now())",
            ("i", m.Inst), ("a", anio + 1)));
        Assert.Equal("42501", await EnBd(m.Inst, "DELETE FROM planilla.periodo_pago WHERE id = @id", ("id", id)));
    }

    // ---------------------------------------------------------------- esquema salarial

    [Fact]
    public async Task Esquema_rige_cuando_otra_persona_lo_aprueba_y_el_nuevo_cierra_el_anterior()
    {
        var m = await Armar("ins-esq");
        var url = $"/planillas/personas/{m.Persona}";
        object Alta(string e, string desde) => new { esquema = e, respaldo = "Resolucion 1", vigenteDesde = desde };

        Assert.Equal(HttpStatusCode.Forbidden, (await m.Ver.PostAsJsonAsync(url + "/perfiles", Alta("Compuesto", "2026-01-01"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Calcula.PostAsJsonAsync(url + "/perfiles", new { esquema = "Otro" })).StatusCode);
        await Json(await m.Calcula.PostAsJsonAsync(url + "/perfiles", Alta("Compuesto", "2026-01-01")), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Conflict, (await m.Calcula.PostAsJsonAsync(url + "/perfiles", Alta("Global", "2026-01-01"))).StatusCode);

        async Task<JsonElement> Fila() => (await Leer(m.Ver, $"/planillas/personas?q=ins-esq-1")).GetProperty("personas").EnumerateArray().Single();
        Assert.Equal((JsonValueKind.Null, 1), ((await Fila()).GetProperty("esquema").ValueKind, (await Fila()).GetProperty("pendientes").GetInt32()));

        Assert.Equal(HttpStatusCode.Forbidden, (await Resolver(m.Calcula, await Pendiente(m.Revisa, "perfil"), "aprobar")).StatusCode);
        await Json(await Resolver(m.Revisa, await Pendiente(m.Revisa, "perfil"), "aprobar"), HttpStatusCode.NoContent);
        Assert.Equal("Compuesto", (await Fila()).GetProperty("esquema").GetString());

        await Json(await m.Calcula.PostAsJsonAsync(url + "/perfiles", Alta("Global", "2026-06-01")), HttpStatusCode.Created);
        await Json(await Resolver(m.Revisa, await Pendiente(m.Revisa, "perfil"), "aprobar"), HttpStatusCode.NoContent);
        var perfiles = (await Leer(m.Ver, url)).GetProperty("perfiles").EnumerateArray().ToList();
        Assert.Equal(new[] { ("Global", null), ("Compuesto", "2026-06-01") },
            perfiles.Select(x => (x.GetProperty("esquema").GetString()!, x.GetProperty("vigenteHasta").GetString())));
    }

    [Fact]
    public async Task Nadie_resuelve_lo_que_propuso_ni_sus_propios_datos_tampoco_en_la_bd()
    {
        var m = await Armar("ins-prop");
        // Revisa tambien puede calcular: propone para otra persona y no puede aprobarlo.
        await Json(await m.Revisa.PostAsJsonAsync($"/planillas/personas/{m.Persona}/perfiles", new { esquema = "Compuesto", respaldo = "R", vigenteDesde = "2026-01-01" }), HttpStatusCode.Created);
        var f = await Pendiente(m.Revisa, "perfil");
        Assert.Contains("otra persona", f.GetProperty("impedimento").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Resolver(m.Revisa, f, "aprobar")).StatusCode);

        // Un esquema de la persona ligada a quien revisa, propuesto por otra.
        long propia;
        await using (var db = m.D.Admin()) propia = (await db.Usuarios.AsNoTracking().SingleAsync(u => u.Id == m.UsuarioRevisa)).PersonaId!.Value;
        await Json(await m.Calcula.PostAsJsonAsync($"/planillas/personas/{propia}/perfiles", new { esquema = "Global", respaldo = "R", vigenteDesde = "2026-01-01" }), HttpStatusCode.Created);
        var suya = (await Leer(m.Revisa, "/planillas/revision")).EnumerateArray().Single(x => x.GetProperty("personaId").GetInt64() == propia);
        Assert.Contains("otra persona", suya.GetProperty("impedimento").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Resolver(m.Revisa, suya, "aprobar")).StatusCode);
        Assert.Equal("23514", await EnBd(m.Inst, "UPDATE planilla.perfil_pago SET estado = 'Aprobado', resuelto_por = @u, resuelto_en = now() WHERE id = @id",
            ("u", m.UsuarioRevisa), ("id", suya.GetProperty("id").GetInt64())));
    }

    // ---------------------------------------------------------------- cuenta de pago

    [Fact]
    public async Task Cuenta_exige_clave_e_iban_valido_y_nunca_sale_completa()
    {
        var m = await Armar("ins-cta");
        var iban = InsumosPlanillaTests.IbanDePrueba(71234567);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Titular.PostAsJsonAsync(Mi + "/cuenta", new { iban, respaldo = "x" })).StatusCode); // sin clave
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Titular.PostAprobarAsync(Mi + "/cuenta", "otra-clave", JsonContent.Create(new { iban, respaldo = "x" }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Cuenta(m.Titular, "CR00" + iban[4..])).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Leer(m.Titular, Mi)).GetProperty("cuentaPendiente").ValueKind);

        await Json(await Cuenta(m.Titular, iban.ToLowerInvariant()));
        var cuerpos = new List<string>
        {
            await m.Titular.GetStringAsync(Mi), await m.Revisa.GetStringAsync("/planillas/revision"), await m.Ver.GetStringAsync($"/planillas/personas/{m.Persona}"),
        };
        Assert.All(cuerpos, x => { Assert.Contains(iban[^4..], x); Assert.DoesNotContain(iban[4..18], x); });
        Assert.DoesNotContain(iban[4..18], await EnBd(m.Inst, "SELECT iban_cifrado FROM planilla.cuenta_pago WHERE persona_id = @p", ("p", m.Persona)));
        await using var db = m.D.Admin();
        foreach (var b in await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync())
            Assert.DoesNotContain(iban[^4..], (b.ValorAnterior ?? "") + (b.ValorNuevo ?? ""));
    }

    [Fact]
    public async Task Cuenta_se_aprueba_escribiendola_de_nuevo_y_la_anterior_rige_mientras_tanto()
    {
        var m = await Armar("ins-apr");
        var (a, b) = (InsumosPlanillaTests.IbanDePrueba(1), InsumosPlanillaTests.IbanDePrueba(2));
        await Json(await Cuenta(m.Titular, a));
        var f = await Pendiente(m.Revisa, "cuenta");
        Assert.Equal(HttpStatusCode.BadRequest, (await Resolver(m.Revisa, f, "aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Resolver(m.Revisa, f, "aprobar", b)).StatusCode);

        // La persona corrige mientras la revisan: la version anterior ya no se puede aprobar.
        await Json(await Cuenta(m.Titular, a));
        Assert.Equal(HttpStatusCode.Conflict, (await Resolver(m.Revisa, f, "aprobar", a)).StatusCode);
        await Json(await Resolver(m.Revisa, await Pendiente(m.Revisa, "cuenta"), "aprobar", a), HttpStatusCode.NoContent);

        await Json(await Cuenta(m.Titular, b));
        var mia = await Leer(m.Titular, Mi);
        Assert.Equal((a[^4..], b[^4..]), (mia.GetProperty("cuentaVigente").GetProperty("ultimos4").GetString(), mia.GetProperty("cuentaPendiente").GetProperty("ultimos4").GetString()));

        // Rechazo con motivo visible para la persona; la vigente no cambia.
        f = await Pendiente(m.Revisa, "cuenta");
        Assert.Equal(HttpStatusCode.BadRequest, (await Resolver(m.Revisa, f, "rechazar")).StatusCode);
        await Json(await Resolver(m.Revisa, f, "rechazar", motivo: "No coincide el titular"), HttpStatusCode.NoContent);
        mia = await Leer(m.Titular, Mi);
        Assert.Equal((a[^4..], "No coincide el titular"), (mia.GetProperty("cuentaVigente").GetProperty("ultimos4").GetString(), mia.GetProperty("cuentaRechazada").GetProperty("motivoRechazo").GetString()));

        // Segundo cambio el mismo dia: la nueva rige desde manana y no se traslapan.
        await Json(await Cuenta(m.Titular, b));
        await Json(await Resolver(m.Revisa, await Pendiente(m.Revisa, "cuenta"), "aprobar", b), HttpStatusCode.NoContent);
        Assert.Equal("1", await EnBd(m.Inst, "SELECT count(*) FROM planilla.cuenta_pago WHERE persona_id = @p AND estado = 'Aprobado' AND vigente_hasta IS NULL", ("p", m.Persona)));
    }

    [Fact]
    public async Task Cuenta_repetida_en_otra_persona_se_alerta_a_quien_revisa()
    {
        var m = await Armar("ins-rep");
        var iban = InsumosPlanillaTests.IbanDePrueba(9);
        await Json(await Cuenta(m.Titular, iban));
        await Json(await Resolver(m.Revisa, await Pendiente(m.Revisa, "cuenta"), "aprobar", iban), HttpStatusCode.NoContent);
        await Json(await Cuenta(m.Otra, iban));
        Assert.Contains("misma cuenta", (await Pendiente(m.Revisa, "cuenta")).GetProperty("alertas")[0].GetString());
    }

    [Fact]
    public async Task El_cambio_de_cuenta_avisa_a_la_persona_titular_y_a_quien_revisa()
    {
        var m = await Armar("ins-not");
        await Json(await Cuenta(m.Titular, InsumosPlanillaTests.IbanDePrueba(5)));
        await using (var db = m.D.Admin())
            await new GeneradorEventos(db, new NotificacionRepositorio(db), new EntregaRepositorio(db), new CursorNotificacionRepositorio(db), new ResolutorDestinatarios(db))
                .GenerarEventosAsync(m.Inst, DateTimeOffset.UtcNow);
        await using var leer = m.D.Admin();
        var n = await leer.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == m.Inst).Select(x => new { x.UsuarioId, x.Tipo }).ToListAsync();
        Assert.Contains(n, x => x.UsuarioId == m.UsuarioTitular && x.Tipo == "planilla_cuenta_solicitada");
        Assert.Contains(n, x => x.UsuarioId == m.UsuarioRevisa && x.Tipo == "planilla_insumo_por_revisar");
        Assert.DoesNotContain(n, x => x.UsuarioId == m.UsuarioTitular && x.Tipo == "planilla_insumo_por_revisar");
    }

    // ---------------------------------------------------------------- creditos fiscales

    [Fact]
    public async Task Credito_solo_por_dependiente_registrado_y_sigue_enlazado_tras_actualizar_los_datos()
    {
        var m = await Armar("ins-cre");
        await Dependiente(m, m.Persona, ("1-2345-6789", "Ana", Parentesco.Hijo), ("2-1111-2222", "Luis", Parentesco.Conyuge), ("3-1", "Abuela", Parentesco.Madre));
        object Alta(string tipo, string id) => new { tipo, identificacion = id, respaldo = "Declaracion jurada", vigenteDesde = "2026-01-01" };
        Assert.Equal(2, (await Leer(m.Titular, Mi)).GetProperty("dependientes").GetArrayLength());
        foreach (var (tipo, id) in new[] { ("Hijo", "9-9999-9999"), ("Hijo", "2-1111-2222"), ("Conyuge", "3-1"), ("Otro", "1-2345-6789") })
            Assert.Equal(HttpStatusCode.BadRequest, (await m.Titular.PostAsJsonAsync(Mi + "/creditos", Alta(tipo, id))).StatusCode);

        await Json(await m.Titular.PostAsJsonAsync(Mi + "/creditos", Alta("Hijo", "1-2345-6789")));
        await Json(await Resolver(m.Revisa, await Pendiente(m.Revisa, "credito"), "aprobar"), HttpStatusCode.NoContent);

        // El expediente reemplaza las filas de dependientes: el credito se conserva y muestra el nombre nuevo.
        await Dependiente(m, m.Persona, ("123456789", "Ana Lucia", Parentesco.Hijo));
        var c = (await Leer(m.Titular, Mi)).GetProperty("creditos")[0];
        Assert.Equal(("Ana Lucia", "Aprobado"), (c.GetProperty("dependiente").GetString(), c.GetProperty("estado").GetString()));

        // Renunciar cierra la vigencia; no se puede con fecha pasada ni dos veces, ni sobre un credito ajeno.
        var url = $"{Mi}/creditos/{c.GetProperty("id").GetInt64()}/cerrar";
        var hasta = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)).ToString("yyyy-MM-dd");
        Assert.Equal(HttpStatusCode.NotFound, (await m.Otra.PostAsJsonAsync(url, new { hasta })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Titular.PostAsJsonAsync(url, new { hasta = "2026-02-01" })).StatusCode);
        await Json(await m.Titular.PostAsJsonAsync(url, new { hasta }));
        Assert.Equal(HttpStatusCode.Conflict, (await m.Titular.PostAsJsonAsync(url, new { hasta })).StatusCode);
    }

    [Fact]
    public async Task Dependiente_declarado_por_dos_personas_alerta_solo_a_quien_revisa()
    {
        var m = await Armar("ins-dup");
        await Dependiente(m, m.Persona, ("1-2345-6789", "Ana", Parentesco.Hijo));
        await Dependiente(m, m.OtraPersona, ("123456789", "Ana", Parentesco.Hijo));
        var alta = new { tipo = "Hijo", identificacion = "1-2345-6789", respaldo = "D", vigenteDesde = "2026-01-01" };
        await Json(await m.Titular.PostAsJsonAsync(Mi + "/creditos", alta));
        await Json(await Resolver(m.Revisa, await Pendiente(m.Revisa, "credito"), "aprobar"), HttpStatusCode.NoContent);
        var r = await m.Otra.PostAsJsonAsync(Mi + "/creditos", alta);
        Assert.DoesNotContain("ins-dup-1", await r.Content.ReadAsStringAsync());
        await Json(r);
        Assert.Contains("ins-dup-1", (await Pendiente(m.Revisa, "credito")).GetProperty("alertas")[0].GetString());
    }

    [Fact]
    public async Task Los_creditos_los_resuelve_solo_la_persona_responsable_y_los_suyos_otra()
    {
        var m = await Armar("ins-res");
        var otraRevisora = await UsuarioPlanilla(m.D, m.Inst, "r2@ins-res.test", null, "ver", "revisar");
        var otra = m.D.Cliente(otraRevisora, m.Inst);
        async Task<long> PersonaDe(long u) { await using var db = m.D.Admin(); return (await db.Usuarios.Where(x => x.Id == u).Select(x => x.PersonaId).SingleAsync())!.Value; }
        var personaRevisa = await PersonaDe(m.UsuarioRevisa);
        await Dependiente(m, m.Persona, ("1-2345-6789", "Ana", Parentesco.Hijo));
        await Dependiente(m, personaRevisa, ("5-5555-5555", "Eva", Parentesco.Hijo));
        object Alta(string id) => new { tipo = "Hijo", identificacion = id, respaldo = "D", vigenteDesde = "2026-01-01" };

        // Otra revisora ve la solicitud, con el motivo por el que no la resuelve.
        await Json(await m.Titular.PostAsJsonAsync(Mi + "/creditos", Alta("1-2345-6789")));
        var f = await Pendiente(otra, "credito");
        Assert.Contains("responsable", f.GetProperty("impedimento").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Resolver(otra, f, "aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Resolver(otra, f, "rechazar", motivo: "x")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Pendiente(m.Revisa, "credito")).GetProperty("impedimento").ValueKind);
        await Json(await Resolver(m.Revisa, f, "aprobar"), HttpStatusCode.NoContent);

        // El credito de la responsable lo resuelve otra persona.
        await Json(await m.Revisa.PostAsJsonAsync(Mi + "/creditos", Alta("5-5555-5555")));
        f = await Pendiente(otra, "credito");
        Assert.Equal(HttpStatusCode.Forbidden, (await Resolver(m.Revisa, f, "aprobar")).StatusCode);
        await Json(await Resolver(otra, f, "aprobar"), HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Sin_responsable_designada_no_se_resuelven_creditos()
    {
        var m = await Armar("ins-sin");
        await Dependiente(m, m.Persona, ("1-2345-6789", "Ana", Parentesco.Hijo));
        await Json(await m.Titular.PostAsJsonAsync(Mi + "/creditos", new { tipo = "Hijo", identificacion = "1-2345-6789", respaldo = "D", vigenteDesde = "2026-01-01" }));
        await EnBd(m.Inst, "UPDATE planilla.configuracion_planilla SET responsable_creditos_id = NULL");
        Assert.Equal(HttpStatusCode.Conflict, (await Resolver(m.Revisa, await Pendiente(m.Revisa, "credito"), "aprobar")).StatusCode);
        Assert.Contains((await Leer(m.Ver, "/planillas/configuracion/pendientes")).EnumerateArray(), x => x.GetProperty("codigo").GetString() == "responsable_creditos");

        // Solo se designa a quien tiene acceso para revisar en la MISMA institucion.
        var ajena = await Armar("ins-sin-b");
        foreach (var id in new[] { m.UsuarioTitular, ajena.UsuarioRevisa, 0 })
            Assert.Equal(HttpStatusCode.BadRequest, (await m.Configura.PutAsJsonAsync("/planillas/configuracion", new { responsableCreditosId = id })).StatusCode);
        var revisores = (await Leer(m.Configura, "/planillas/configuracion/revisores")).EnumerateArray().Select(x => x.GetProperty("id").GetInt64());
        Assert.Equal([m.UsuarioRevisa], revisores);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Ver.GetAsync("/planillas/configuracion/revisores")).StatusCode);
    }

    [Fact]
    public async Task Pago_mensual_con_adelanto_a_mitad_de_mes()
    {
        var m = await Armar("ins-ade");
        Task<HttpResponseMessage> Configurar(object c) => m.Configura.PutAsJsonAsync("/planillas/configuracion", c);
        Assert.Equal(HttpStatusCode.BadRequest, (await Configurar(new { frecuenciaPago = "Semanal", adelantoQuincenal = true })).StatusCode);
        Assert.True((await Json(await Configurar(new { frecuenciaPago = "Mensual", adelantoQuincenal = true }))).GetProperty("adelantoQuincenal").GetBoolean());

        const int anio = 2027; // 15 de mayo y 15 de agosto caen en fin de semana
        var lista = (await Json(await m.Configura.PostAsJsonAsync("/planillas/periodos/generar", new { anio, diasPagoAntes = 0, diasCorteAntes = 3 }))).EnumerateArray().ToList();
        Assert.Equal(12, lista.Count); // sigue siendo un periodo por mes
        Assert.Equal(["2027-01-15", "2027-05-14", "2027-08-13"], new[] { 0, 4, 7 }.Select(i => lista[i].GetProperty("fechaAdelanto").GetString()));

        var id = lista[0].GetProperty("id").GetInt64();
        await Json(await m.Configura.PutAsJsonAsync($"/planillas/periodos/{id}", new { fechaAdelanto = "2027-01-14" }));
        foreach (var mala in new[] { "2026-12-31", "2027-01-29" })
            Assert.Equal(HttpStatusCode.BadRequest, (await m.Configura.PutAsJsonAsync($"/planillas/periodos/{id}", new { fechaAdelanto = mala })).StatusCode);
        Assert.Equal("23514", await EnBd(m.Inst, "UPDATE planilla.periodo_pago SET fecha_adelanto = fecha_pago WHERE id = @id", ("id", id)));
        Assert.Equal("23514", await EnBd(m.Inst, "UPDATE planilla.periodo_pago SET hasta = hasta - 1 WHERE id = @id", ("id", id)));

        // Cambiar a otra frecuencia quita el adelanto.
        Assert.False((await Json(await Configurar(new { frecuenciaPago = "Quincenal" }))).GetProperty("adelantoQuincenal").GetBoolean());
    }

    [Fact]
    public async Task Solo_un_conyuge_vigente_a_la_vez()
    {
        var m = await Armar("ins-con");
        await Dependiente(m, m.Persona, ("11", "A", Parentesco.Conyuge), ("22", "B", Parentesco.Conyuge));
        foreach (var (id, esperado) in new[] { ("11", HttpStatusCode.NoContent), ("22", HttpStatusCode.Conflict) })
        {
            await Json(await m.Titular.PostAsJsonAsync(Mi + "/creditos", new { tipo = "Conyuge", identificacion = id, respaldo = "D", vigenteDesde = "2026-01-01" }));
            Assert.Equal(esperado, (await Resolver(m.Revisa, await Pendiente(m.Revisa, "credito"), "aprobar")).StatusCode);
        }
    }

    // ---------------------------------------------------------------- acceso y aislamiento

    [Fact]
    public async Task Autoservicio_no_exige_planilla_ver_y_no_abre_el_resto_del_modulo()
    {
        var m = await Armar("ins-acc");
        await Leer(m.Titular, Mi);
        foreach (var url in new[] { "/planillas/personas", $"/planillas/personas/{m.Persona}", "/planillas/revision", "/planillas/periodos" })
            Assert.Equal(HttpStatusCode.Forbidden, (await m.Titular.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Ver.GetAsync("/planillas/revision")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await m.Ver.GetAsync(Mi)).StatusCode); // usuario sin funcionario

        await using (var db = m.D.Admin()) await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[]'::jsonb WHERE id = {0}", m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Titular.GetAsync(Mi)).StatusCode);
    }

    [Fact]
    public async Task Otra_institucion_no_ve_ni_resuelve_insumos()
    {
        var a = await Armar("ins-ais-a");
        var b = await Armar("ins-ais-b");
        await Json(await Cuenta(a.Titular, InsumosPlanillaTests.IbanDePrueba(3)));
        await Json(await a.Calcula.PostAsJsonAsync($"/planillas/personas/{a.Persona}/perfiles", new { esquema = "Compuesto", respaldo = "R", vigenteDesde = "2026-01-01" }), HttpStatusCode.Created);
        await Dependiente(a, a.Persona, ("55", "Z", Parentesco.Hijo));
        await Json(await a.Titular.PostAsJsonAsync(Mi + "/creditos", new { tipo = "Hijo", identificacion = "55", respaldo = "D", vigenteDesde = "2026-01-01" }));
        await Json(await a.Configura.PutAsJsonAsync("/planillas/configuracion", new { frecuenciaPago = "Mensual" }));
        await Json(await a.Configura.PostAsJsonAsync("/planillas/periodos/generar", new { anio = DateTime.UtcNow.Year, diasPagoAntes = 0, diasCorteAntes = 0 }));

        Assert.Equal(0, (await Leer(b.Revisa, "/planillas/revision")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await b.Ver.GetAsync($"/planillas/personas/{a.Persona}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Calcula.PostAsJsonAsync($"/planillas/personas/{a.Persona}/perfiles", new { esquema = "Global", respaldo = "R", vigenteDesde = "2026-01-01" })).StatusCode);
        foreach (var f in (await Leer(a.Revisa, "/planillas/revision")).EnumerateArray())
            Assert.Equal(HttpStatusCode.NotFound, (await Resolver(b.Revisa, f, "rechazar", motivo: "x")).StatusCode);

        // La RLS por si sola: sin filtro, B no ve ni escribe filas de A, y nadie borra.
        foreach (var t in new[] { "perfil_pago", "cuenta_pago", "credito_fiscal", "periodo_pago" })
        {
            Assert.NotEqual("0", await EnBd(a.Inst, $"SELECT count(*) FROM planilla.{t}"));
            Assert.Equal("0", await EnBd(b.Inst, $"SELECT count(*) FROM planilla.{t}"));
            Assert.Equal("42501", await EnBd(a.Inst, $"DELETE FROM planilla.{t}"));
        }
        Assert.Equal("42501", await EnBd(b.Inst,
            "INSERT INTO planilla.perfil_pago (institucion_id, persona_id, esquema, respaldo, vigente_desde, estado, propuesto_por, propuesto_en) VALUES (@i, @p, 'Global', 'x', DATE '2030-01-01', 'Propuesto', 1, now())",
            ("i", a.Inst), ("p", a.Persona)));
        Assert.Equal("23503", await EnBd(b.Inst,
            "INSERT INTO planilla.perfil_pago (institucion_id, persona_id, esquema, respaldo, vigente_desde, estado, propuesto_por, propuesto_en) VALUES (@i, @p, 'Global', 'x', DATE '2030-01-01', 'Propuesto', 1, now())",
            ("i", b.Inst), ("p", a.Persona)));
    }
}
