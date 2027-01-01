using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Planillas.AumentoEscala;
using Gente360.Infraestructura.Planillas.Escala;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using static Gente360.Pruebas.Planillas.SemillaAumentoEscala;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 38 (§7.3, §8): pestaña de acciones de la escala (avance, montos, no generadas), generación automática tras aprobar por
/// HTTP con step-up, «Generar acciones» con planilla.calcular, bitácora y aviso sin montos, aislamiento entre instituciones.
/// </summary>
public class AccionesEscalaApiTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    /// <summary>Generador que siempre falla (simula un error después de la aprobación).</summary>
    private sealed class GeneradorQueFalla : IGeneradorAccionesEscala
    {
        public Task<IReadOnlyList<EvaluacionNombramiento>> EvaluarAsync(long inst, long escalaId, CancellationToken ct) =>
            throw new InvalidOperationException("falla simulada");
        public Task<ResultadoGeneracion> GenerarAsync(long inst, long escalaId, long actorUsuarioId, CancellationToken ct) =>
            throw new InvalidOperationException("falla simulada");
        public Task<IReadOnlyList<(long PersonaId, long NombramientoId)>> SinAccionAsync(long inst, long escalaId, CancellationToken ct) =>
            throw new InvalidOperationException("falla simulada");
    }

    private static HttpClient Con(WebApplicationFactory<Program> f, long usuario, long inst)
    {
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode esperado)
    {
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode}: {texto}");
        return JsonDocument.Parse(texto).RootElement.Clone();
    }

    private static Task<HttpResponseMessage> Aprobar(HttpClient c, long escala) => c.PostAprobarAsync($"/planillas/escalas/{escala}/aprobar");

    private static Task<HttpResponseMessage> GenerarHttp(HttpClient c, long escala) => c.PostAsync($"/planillas/escalas/{escala}/acciones/generar", null);

    private async Task<long> Contar(string sql, long inst)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("i", inst);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private Task<long> FilasVivas(long inst) =>
        Contar("SELECT count(*) FROM planilla.salario_reconocido WHERE institucion_id = @i AND anulado_en IS NULL", inst);

    [Fact]
    public async Task aprobar_genera_y_la_pestana_muestra_avance_y_montos()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear(escala2Aprobada: false);

        await Json(await Aprobar(m.D.Cliente(m.Rev, m.Inst), m.Escala2), HttpStatusCode.OK);

        var r = await Json(await m.Entorno.CVer.GetAsync($"/planillas/escalas/{m.Escala2}/acciones"), HttpStatusCode.OK);
        Assert.Equal(m.Escala2, r.GetProperty("escalaId").GetInt64());
        Assert.Equal(2, r.GetProperty("numero").GetInt32());
        Assert.True(r.GetProperty("generable").GetBoolean());
        var avance = r.GetProperty("avance");
        Assert.Equal(4, avance.GetProperty("generadas").GetInt32());
        Assert.Equal(4, avance.GetProperty("pendientesEnviar").GetInt32());
        Assert.Equal(0, avance.GetProperty("enFirma").GetInt32());
        Assert.Equal(0, avance.GetProperty("aplicadas").GetInt32());
        Assert.Equal(4, r.GetProperty("acciones").GetArrayLength());
        Assert.Equal(0, r.GetProperty("noGeneradas").GetArrayLength());

        var p2 = r.GetProperty("acciones").EnumerateArray().Single(a => a.GetProperty("personaId").GetInt64() == m.P2.Id);
        Assert.Equal("AumentoConTraslado", p2.GetProperty("resultado").GetString());
        Assert.Equal("1050000.00", p2.GetProperty("montoNuevo").GetString());
        Assert.Equal("1020000.00", p2.GetProperty("compuestoAnterior").GetString());
        Assert.Equal("800000.00", p2.GetProperty("montoAnterior").GetString());
        Assert.Equal("PendienteEnviar", p2.GetProperty("estadoAccion").GetString());
        Assert.Equal("AumentoEscala", p2.GetProperty("clase").GetString());
        Assert.Equal(m.P2.NombramientoId, p2.GetProperty("nombramientoId").GetInt64());
        Assert.Equal(A2.ToString("yyyy-MM-dd"), p2.GetProperty("rigeDesde").GetString());
    }

    [Fact]
    public async Task falla_al_generar_no_revierte_la_aprobacion()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear(escala2Aprobada: false);

        await using (var fallida = new FabricaApi(pg.CadenaApp))
        {
            await using var conFalla = fallida.WithWebHostBuilder(b =>
                b.ConfigureTestServices(sv => sv.AddScoped<IGeneradorAccionesEscala, GeneradorQueFalla>()));
            var rev = conFalla.CreateClient();
            rev.DefaultRequestHeaders.Add("X-Usuario", m.Rev.ToString());
            rev.DefaultRequestHeaders.Add("X-Institucion", m.Inst.ToString());
            var d = await Json(await Aprobar(rev, m.Escala2), HttpStatusCode.OK);
            Assert.Equal("Aprobada", d.GetProperty("estado").GetString());
        }

        Assert.Equal(0, await FilasVivas(m.Inst));
        var pestana = await Json(await m.Entorno.CVer.GetAsync($"/planillas/escalas/{m.Escala2}/acciones"), HttpStatusCode.OK);
        Assert.Equal(0, pestana.GetProperty("avance").GetProperty("generadas").GetInt32());

        var g = await Json(await GenerarHttp(m.D.Cliente(m.Calc, m.Inst), m.Escala2), HttpStatusCode.OK);
        Assert.Equal(4, g.GetProperty("generadas").GetInt32());
        Assert.Equal(0, g.GetProperty("yaExistian").GetInt32());
        Assert.Equal(0, g.GetProperty("noGeneradas").GetInt32());
        Assert.Equal(4, await FilasVivas(m.Inst));
    }

    [Fact]
    public async Task generar_en_paralelo_no_duplica()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();

        // Pool amplio: con el del fixture (MaxPoolSize=1) las peticiones se serializarian y nunca competirian.
        var cadena = new NpgsqlConnectionStringBuilder(pg.CadenaApp) { MaxPoolSize = 30 }.ConnectionString;
        await using var f = new FabricaApi(cadena);
        var calc = Con(f, m.Calc, m.Inst);
        var respuestas = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => GenerarHttp(calc, m.Escala2)));

        int generadas = 0, yaExistian = 0;
        foreach (var r in respuestas)
        {
            var j = await Json(r, HttpStatusCode.OK);
            var (g, y) = (j.GetProperty("generadas").GetInt32(), j.GetProperty("yaExistian").GetInt32());
            // Cada respuesta ve a lo sumo las 4 personas: las que escribio, las que choco con otra peticion y las que ya filtro.
            Assert.InRange(g + y, 0, 4);
            Assert.Equal(0, j.GetProperty("noGeneradas").GetInt32());
            generadas += g;
            yaExistian += y;
        }
        Assert.Equal(4, generadas);
        // yaExistian NO suma 20 de forma determinista: solo cuenta los choques con el indice unico (dos peticiones evaluaron a la
        // persona antes de que la otra confirmara). La peticion que evalua DESPUES de que otra confirmo ya no la ve como candidata
        // (ConFilaAsync la filtra en silencio) y no la cuenta. Lo cierto: entre 0 y 5 x 4 = 20.
        Assert.InRange(yaExistian, 0, 20);
        Assert.Equal(4, await FilasVivas(m.Inst));
        Assert.Equal(4, await Contar(
            "SELECT count(DISTINCT persona_id) FROM planilla.salario_reconocido WHERE institucion_id = @i AND anulado_en IS NULL", m.Inst));
        Assert.Equal(4, await Contar("SELECT count(*) FROM public.solicitud_accion_personal WHERE institucion_id = @i AND escala_numero = 2", m.Inst));
    }

    [Fact]
    public async Task avance_no_cuenta_anuladas_y_los_baldes_suman_las_generadas()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        await Json(await GenerarHttp(m.D.Cliente(m.Calc, m.Inst), m.Escala2), HttpStatusCode.OK);

        var filas = new Dictionary<long, (long Fila, long Accion)>();
        await using (var cn = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await cn.OpenAsync();
            await using (var q = new NpgsqlCommand(
                "SELECT persona_id, id, accion_id FROM planilla.salario_reconocido WHERE institucion_id = @i AND escala_id = @e", cn))
            {
                q.Parameters.AddWithValue("i", m.Inst);
                q.Parameters.AddWithValue("e", m.Escala2);
                await using var rd = await q.ExecuteReaderAsync();
                while (await rd.ReadAsync()) filas[rd.GetInt64(0)] = (rd.GetInt64(1), rd.GetInt64(2));
            }
            // P1: accion cancelada con su fila anulada (el camino normal). P2: fila VIVA con la accion Rechazada (dato inesperado).
            await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
            foreach (var (accion, estado) in new[] { (filas[m.P1.Id].Accion, "Cancelada"), (filas[m.P2.Id].Accion, "Rechazada") })
            {
                await using var up = new NpgsqlCommand("UPDATE public.solicitud_accion_personal SET estado = @s WHERE id = @a", cn);
                up.Parameters.AddWithValue("s", estado);
                up.Parameters.AddWithValue("a", accion);
                await up.ExecuteNonQueryAsync();
            }
        }
        await s.Anular(m, filas[m.P1.Id].Fila);
        await s.Aplicar(m, filas[m.P3.Id].Fila); // P3 aplicada; P4 sigue pendiente de enviar

        var avance = (await Json(await m.Entorno.CVer.GetAsync($"/planillas/escalas/{m.Escala2}/acciones"), HttpStatusCode.OK))
            .GetProperty("avance");
        int V(string k) => avance.GetProperty(k).GetInt32();
        Assert.Equal(2, V("anuladas"));
        Assert.Equal(1, V("aplicadas"));
        Assert.Equal(1, V("pendientesEnviar"));
        Assert.Equal(0, V("enFirma"));
        Assert.Equal(0, V("pendientesAplicar"));
        Assert.Equal(2, V("generadas"));
        Assert.Equal(V("generadas"), V("pendientesEnviar") + V("enFirma") + V("pendientesAplicar") + V("aplicadas"));
    }

    /// <summary>Bitacora que falla solo al registrar la generacion de acciones (lo demas lo ignora).</summary>
    private sealed class BitacoraQueFallaAlGenerar : IBitacoraServicio
    {
        public Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior = null, CancellationToken ct = default) =>
            accion == "escala_acciones_generadas" ? throw new InvalidOperationException("bitacora caida") : Task.CompletedTask;
        public Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior, string? valorNuevo, CancellationToken ct = default) =>
            Registrar(accion, entidad, entidadId, valorAnterior, ct);
    }

    private static HttpClient ConBitacoraCaida(FabricaApi f, out WebApplicationFactory<Program> conFalla, long usuario, long inst)
    {
        conFalla = f.WithWebHostBuilder(b => b.ConfigureTestServices(sv => sv.AddScoped<IBitacoraServicio, BitacoraQueFallaAlGenerar>()));
        var c = conFalla.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    [Fact]
    public async Task falla_de_bitacora_tras_generar_no_oculta_la_generacion()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();

        await using var f = new FabricaApi(pg.CadenaApp);
        var calc = ConBitacoraCaida(f, out var conFalla, m.Calc, m.Inst);
        await using (conFalla)
        {
            var g = await Json(await GenerarHttp(calc, m.Escala2), HttpStatusCode.OK);
            Assert.Equal(4, g.GetProperty("generadas").GetInt32());
        }
        Assert.Equal(4, await FilasVivas(m.Inst));
    }

    [Fact]
    public async Task falla_de_bitacora_tras_generar_al_aprobar_mantiene_aprobacion_y_acciones()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear(escala2Aprobada: false);

        await using var f = new FabricaApi(pg.CadenaApp);
        var rev = ConBitacoraCaida(f, out var conFalla, m.Rev, m.Inst);
        await using (conFalla)
            Assert.Equal("Aprobada", (await Json(await Aprobar(rev, m.Escala2), HttpStatusCode.OK)).GetProperty("estado").GetString());
        Assert.Equal(4, await FilasVivas(m.Inst));
    }

    [Fact]
    public async Task generar_exige_planilla_calcular()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();

        Assert.Equal(HttpStatusCode.Forbidden, (await GenerarHttp(m.Entorno.CVer, m.Escala2)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GenerarHttp(m.D.Cliente(m.Admin, m.Inst), m.Escala2)).StatusCode);
        Assert.Equal(0, await FilasVivas(m.Inst));

        var inicial = await Json(await GenerarHttp(m.D.Cliente(m.Calc, m.Inst), m.Escala1), HttpStatusCode.Conflict);
        Assert.Equal("escala_inicial", inicial.GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task no_generadas_con_motivo()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var sinPerfil = await s.Persona(m, Ingreso, await s.Plaza(m, m.CategoriaC), esquema: null);

        var r = await Json(await m.Entorno.CVer.GetAsync($"/planillas/escalas/{m.Escala2}/acciones"), HttpStatusCode.OK);
        var ng = Assert.Single(r.GetProperty("noGeneradas").EnumerateArray());
        Assert.Equal("sin_perfil_pago", ng.GetProperty("motivo").GetString());
        Assert.Equal(sinPerfil.Id, ng.GetProperty("personaId").GetInt64());
        Assert.Equal(sinPerfil.NombramientoId, ng.GetProperty("nombramientoId").GetInt64());
        Assert.Equal(MotivosNoGenerada.Mensaje(MotivoNoGenerada.SinPerfilPago), ng.GetProperty("mensaje").GetString());

        var g = await Json(await GenerarHttp(m.D.Cliente(m.Calc, m.Inst), m.Escala2), HttpStatusCode.OK);
        Assert.Equal(4, g.GetProperty("generadas").GetInt32());
        Assert.Equal(1, g.GetProperty("noGeneradas").GetInt32());
    }

    [Fact]
    public async Task bitacora_y_aviso_sin_montos()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear(escala2Aprobada: false);

        await Json(await Aprobar(m.D.Cliente(m.Rev, m.Inst), m.Escala2), HttpStatusCode.OK);

        await using (var db = m.D.Admin())
        {
            var bitacora = await db.Bitacora.AsNoTracking().Where(b => b.InstitucionId == m.Inst).ToListAsync();
            var fila = Assert.Single(bitacora, b => b.Accion == "escala_acciones_generadas");
            Assert.Equal("escala_salarial", fila.Entidad);
            Assert.Equal(m.Escala2.ToString(), fila.EntidadId);
            var json = JsonDocument.Parse(fila.ValorAnterior!).RootElement;
            Assert.Equal(4, json.GetProperty("cantidad").GetInt32());
            Assert.Equal(2, json.GetProperty("numero").GetInt32());
            Assert.Equal(m.Escala2, json.GetProperty("escalaId").GetInt64());
            foreach (var b in bitacora)
                foreach (var monto in new[] { "840000", "1050000", "800000" })
                {
                    Assert.DoesNotContain(monto, b.ValorAnterior ?? "");
                    Assert.DoesNotContain(monto, b.ValorNuevo ?? "");
                }
        }

        await using (var app = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = m.Inst }))
        {
            var generador = new GeneradorEventos(app, new NotificacionRepositorio(app), new EntregaRepositorio(app),
                new CursorNotificacionRepositorio(app), new ResolutorDestinatarios(app));
            await generador.GenerarEventosAsync(m.Inst, DateTimeOffset.UtcNow);
        }

        await using (var db = m.D.Admin())
        {
            var avisos = await db.Notificaciones.AsNoTracking()
                .Where(n => n.InstitucionId == m.Inst && n.Tipo == "acciones_pendientes_enviar_firmar").ToListAsync();
            var n = Assert.Single(avisos, x => x.UsuarioId == m.Calc);
            Assert.Equal("Se generaron 4 acciones de personal de la escala n\u00famero 2; est\u00e1n pendientes de enviar a firmar.", n.Cuerpo);
            Assert.DoesNotContain(avisos, x => x.UsuarioId == m.Ver);
        }
    }

    [Fact]
    public async Task otra_institucion_404()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var a = await s.Crear();
        var b = await s.Crear();

        var calcB = b.D.Cliente(b.Calc, b.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await calcB.GetAsync($"/planillas/escalas/{a.Escala2}/acciones")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GenerarHttp(calcB, a.Escala2)).StatusCode);
        Assert.Equal(0, await FilasVivas(a.Inst));
        Assert.Equal(0, await FilasVivas(b.Inst));
    }

    // ---------------------------------------------------------------- N-1: error_al_generar visible

    /// <summary>Decorador de <see cref="ISalarioReconocido"/> que devuelve monto 0 para un nombramiento (la fila viola el CHECK de montos).</summary>
    private sealed class SalarioEnCero(ISalarioReconocido interno, long nombramientoId) : ISalarioReconocido
    {
        public async Task<SalarioBase?> BaseAsync(long institucionId, long nombramiento, DateOnly fecha, CancellationToken ct)
        {
            var b = await interno.BaseAsync(institucionId, nombramiento, fecha, ct);
            return nombramiento == nombramientoId && b is not null ? b with { Monto = 0m } : b;
        }
    }

    /// <summary>Proveedor de log que guarda nivel y mensaje ya formateado (para comprobar el aviso sin montos).</summary>
    private sealed class LogCaptura : ILoggerProvider
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<(LogLevel Nivel, string Mensaje)> Entradas = new();
        public ILogger CreateLogger(string categoryName) => new Registro(this);
        public void Dispose() { }

        private sealed class Registro(LogCaptura dueno) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                dueno.Entradas.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    private static WebApplicationFactory<Program> ConSalarioEnCero(FabricaApi f, long nombramientoId, LogCaptura? log = null) =>
        f.WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
        {
            sv.AddScoped<ISalarioReconocido>(sp =>
                new SalarioEnCero(ActivatorUtilities.CreateInstance<SalarioReconocidoLector>(sp), nombramientoId));
            if (log is not null) sv.AddSingleton<ILoggerProvider>(log);
        }));

    private static readonly string[] Montos = ["840000", "1050000", "1020000", "800000"];

    [Fact]
    public async Task generar_informa_las_personas_con_error_y_las_cuenta_en_bitacora()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();

        await using var f = new FabricaApi(pg.CadenaApp);
        await using var conError = ConSalarioEnCero(f, m.P1.NombramientoId);
        var texto = await (await GenerarHttp(Con(conError, m.Calc, m.Inst), m.Escala2)).Content.ReadAsStringAsync();
        var g = JsonDocument.Parse(texto).RootElement;

        Assert.Equal(3, g.GetProperty("generadas").GetInt32());
        Assert.Equal(1, g.GetProperty("noGeneradas").GetInt32());
        Assert.Equal(1, g.GetProperty("fallidas").GetInt32());
        var fallida = Assert.Single(g.GetProperty("personasFallidas").EnumerateArray());
        Assert.Equal(m.P1.Id, fallida.GetProperty("personaId").GetInt64());
        Assert.Equal(m.P1.NombramientoId, fallida.GetProperty("nombramientoId").GetInt64());
        Assert.False(string.IsNullOrWhiteSpace(fallida.GetProperty("persona").GetString()));
        Assert.Equal("error_al_generar", fallida.GetProperty("motivo").GetString());
        Assert.Equal(MotivosNoGenerada.Mensaje(MotivoNoGenerada.ErrorAlGenerar), fallida.GetProperty("mensaje").GetString());
        foreach (var monto in Montos) Assert.DoesNotContain(monto, texto);
        Assert.Equal(3, await FilasVivas(m.Inst));

        await using var db = m.D.Admin();
        var fila = Assert.Single(await db.Bitacora.AsNoTracking()
            .Where(b => b.InstitucionId == m.Inst && b.Accion == "escala_acciones_generadas").ToListAsync());
        var json = JsonDocument.Parse(fila.ValorAnterior!).RootElement;
        Assert.Equal(3, json.GetProperty("cantidad").GetInt32());
        Assert.Equal(1, json.GetProperty("fallidas").GetInt32());
        var persona = Assert.Single(json.GetProperty("personasFallidas").EnumerateArray());
        Assert.Equal(m.P1.Id, persona.GetProperty("personaId").GetInt64());
        Assert.Equal(m.P1.NombramientoId, persona.GetProperty("nombramientoId").GetInt64());
        foreach (var monto in Montos) Assert.DoesNotContain(monto, fila.ValorAnterior!);
    }

    [Fact]
    public async Task generar_sin_ninguna_generada_igual_deja_las_fallidas_en_bitacora_sin_aviso()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        // Primero se generan las otras tres; luego solo queda P1, que falla.
        await using var f = new FabricaApi(pg.CadenaApp);
        await using var conError = ConSalarioEnCero(f, m.P1.NombramientoId);
        var calc = Con(conError, m.Calc, m.Inst);
        await Json(await GenerarHttp(calc, m.Escala2), HttpStatusCode.OK);
        var g = await Json(await GenerarHttp(calc, m.Escala2), HttpStatusCode.OK);

        Assert.Equal(0, g.GetProperty("generadas").GetInt32());
        Assert.Equal(1, g.GetProperty("fallidas").GetInt32());
        Assert.Equal(m.P1.Id, Assert.Single(g.GetProperty("personasFallidas").EnumerateArray()).GetProperty("personaId").GetInt64());

        await using var db = m.D.Admin();
        var bitacora = await db.Bitacora.AsNoTracking().Where(b => b.InstitucionId == m.Inst).ToListAsync();
        // Una sola fila de "generadas" (la primera corrida); la segunda, sin generadas, no dispara el aviso pero si deja huella.
        Assert.Single(bitacora, b => b.Accion == "escala_acciones_generadas");
        var conError2 = Assert.Single(bitacora, b => b.Accion == "escala_acciones_con_error");
        var json = JsonDocument.Parse(conError2.ValorAnterior!).RootElement;
        Assert.Equal(1, json.GetProperty("fallidas").GetInt32());
        Assert.Equal(m.P1.Id, Assert.Single(json.GetProperty("personasFallidas").EnumerateArray()).GetProperty("personaId").GetInt64());
    }

    [Fact]
    public async Task aprobar_con_una_persona_con_error_lo_registra_en_bitacora_y_en_el_log()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear(escala2Aprobada: false);

        var log = new LogCaptura();
        await using var f = new FabricaApi(pg.CadenaApp);
        await using (var conError = ConSalarioEnCero(f, m.P1.NombramientoId, log))
            Assert.Equal("Aprobada", (await Json(await Aprobar(Con(conError, m.Rev, m.Inst), m.Escala2), HttpStatusCode.OK))
                .GetProperty("estado").GetString());
        Assert.Equal(3, await FilasVivas(m.Inst));

        await using (var db = m.D.Admin())
        {
            var fila = Assert.Single(await db.Bitacora.AsNoTracking()
                .Where(b => b.InstitucionId == m.Inst && b.Accion == "escala_acciones_generadas").ToListAsync());
            var json = JsonDocument.Parse(fila.ValorAnterior!).RootElement;
            Assert.Equal(3, json.GetProperty("cantidad").GetInt32());
            Assert.Equal(1, json.GetProperty("fallidas").GetInt32());
        }

        var aviso = Assert.Single(log.Entradas, e => e.Nivel == LogLevel.Warning && e.Mensaje.Contains("no se pudieron generar"));
        Assert.Contains(m.Escala2.ToString(), aviso.Mensaje);
        foreach (var monto in Montos) Assert.DoesNotContain(monto, aviso.Mensaje);
    }
}
