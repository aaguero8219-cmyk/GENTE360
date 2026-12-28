using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27.1, entrega B: cadena de aprobacion de las solicitudes de carrera. El ultimo paso es la resolucion.</summary>
public class CadenaCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Caso(ResolucionCarreraTests.Mundo M, long JefePersona, long Jefe)
    {
        public string Url(string accion) => $"/carrera/solicitudes/{M.SolicitudId}/{accion}";
        public HttpClient Cli(long usuario) => M.D.Cliente(usuario, M.Inst);
        public Task<HttpResponseMessage> Paso(long usuario, string accion, object? cuerpo = null) => Cli(usuario).PostAsJsonAsync(Url("pasos/" + accion), cuerpo ?? new { });
        public Task<HttpResponseMessage> Resolver(object? cuerpo = null) => Cli(M.UsuarioResolutor).PostAprobarJsonAsync(Url("resolver"), cuerpo ?? new { metodo = "stepup" });
        public Task<HttpResponseMessage> Calcular() => Cli(M.UsuarioAnalista).PostAsJsonAsync(Url("estudio/calcular"), new { });
        public Task<JsonElement> Estudio(long usuario) => Cli(usuario).GetFromJsonAsync<JsonElement>(Url("estudio"));
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string ced)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = ced, Nombre = "Jefa", PrimerApellido = "C",
            Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Solicitud estudiada y aprobable con dos niveles: 1 = jefatura (sin ningun permiso de carrera), 2 = quien resuelve.</summary>
    private async Task<Caso> Armar(string s)
    {
        var m = await new ResolucionCarreraTests(pg).Armar("cad-" + s);
        var jefe = await Persona(m.D, m.Inst, "cad-j-" + s);
        await using (var db = m.D.Admin())
        {
            db.AprobacionesCarrera.AddRange(
                new AprobacionCarrera { InstitucionId = m.Inst, SolicitudId = m.SolicitudId, Orden = 1, AprobadorPersonaId = jefe, Estado = EstadoPasoAprobacion.Pendiente },
                new AprobacionCarrera { InstitucionId = m.Inst, SolicitudId = m.SolicitudId, Orden = 2, AprobadorPersonaId = m.PersonaResolutor, Estado = EstadoPasoAprobacion.Pendiente });
            await db.SaveChangesAsync();
        }
        return new Caso(m, jefe, await m.D.UsuarioPoblacion(m.Inst, $"j{s}@cad.test", jefe));
    }

    private static async Task<List<AprobacionCarrera>> Pasos(Caso c)
    {
        await using var db = c.M.D.Admin();
        return await db.AprobacionesCarrera.AsNoTracking().Where(a => a.SolicitudId == c.M.SolicitudId).OrderBy(a => a.Orden).ToListAsync();
    }

    private async Task<List<string>> Avisos(Caso c, long usuario)
    {
        await using (var app = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = c.M.Inst }))
            await new GeneradorEventos(app, new NotificacionRepositorio(app), new EntregaRepositorio(app), new CursorNotificacionRepositorio(app), new ResolutorDestinatarios(app))
                .GenerarEventosAsync(c.M.Inst, DateTimeOffset.UtcNow);
        await using var db = c.M.D.Admin();
        return await db.Notificaciones.AsNoTracking().Where(n => n.UsuarioId == usuario).Select(n => n.Tipo).ToListAsync();
    }

    [Fact]
    public async Task Los_pasos_quedan_aislados_por_institucion_en_la_base()
    {
        var a = await Armar("rls-a");
        var b = await Armar("rls-b");
        async Task<(int Visibles, int Alteradas)> Como(long inst, long solicitud)
        {
            await using var cn = new Npgsql.NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new Npgsql.NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn)) { set.Parameters.AddWithValue("i", inst.ToString()); await set.ExecuteScalarAsync(); }
            await using var ver = new Npgsql.NpgsqlCommand("SELECT count(*)::int FROM aprobacion_carrera WHERE solicitud_id = @s", cn);
            ver.Parameters.AddWithValue("s", solicitud);
            await using var cambiar = new Npgsql.NpgsqlCommand("UPDATE aprobacion_carrera SET motivo = 'x' WHERE solicitud_id = @s", cn);
            cambiar.Parameters.AddWithValue("s", solicitud);
            return ((int)(await ver.ExecuteScalarAsync())!, await cambiar.ExecuteNonQueryAsync());
        }
        Assert.Equal((2, 2), await Como(a.M.Inst, a.M.SolicitudId));
        Assert.Equal((0, 0), await Como(a.M.Inst, b.M.SolicitudId));
    }

    [Fact]
    public async Task Sin_cadena_resuelve_como_antes()
    {
        var m = await new ResolucionCarreraTests(pg).Armar("cad-sin");
        var cli = m.D.Cliente(m.UsuarioResolutor, m.Inst);
        Assert.Equal(JsonValueKind.Null, (await cli.GetFromJsonAsync<JsonElement>($"/carrera/solicitudes/{m.SolicitudId}/estudio")).GetProperty("cadena").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await cli.PostAprobarJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/resolver", new { metodo = "stepup" })).StatusCode);
    }

    [Fact]
    public async Task No_resuelve_con_pasos_pendientes()
    {
        var c = await Armar("pend");
        var r = await c.Resolver();
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("Faltan pasos", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());

        Assert.Equal(HttpStatusCode.OK, (await c.Paso(c.Jefe, "aprobar")).StatusCode);
        // Quien resuelve no puede cambiar al vuelo lo que ya se aprobo.
        var cambia = new { metodo = "stepup", juicios = new[] { new { tipo = "Capacitacion", id = c.M.Curso, afin = false, fundamento = "x" } } };
        Assert.Equal(HttpStatusCode.Conflict, (await c.Resolver(cambia)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Resolver()).StatusCode);
        Assert.All(await Pasos(c), p => Assert.Equal(EstadoPasoAprobacion.Aprobado, p.Estado));
        await using var db = c.M.D.Admin();
        Assert.Equal(2, await db.Reconocimientos.CountAsync(x => x.SolicitudId == c.M.SolicitudId));
    }

    [Fact]
    public async Task Aprueba_solo_quien_corresponde_y_en_orden()
    {
        var c = await Armar("orden");
        // El del ultimo paso no aprueba "pasos" (su acto es la resolucion) ni salta el anterior; un tercero no ve la solicitud.
        Assert.Equal(HttpStatusCode.Conflict, (await c.Paso(c.M.UsuarioResolutor, "aprobar")).StatusCode);
        var tercero = await c.M.D.Usuario(c.M.Inst, "t@cad-orden.test", false, ("personas", "ver"), ("personas", "ver.todas"), ("carrera", "resolver"));
        Assert.Equal(HttpStatusCode.NotFound, (await c.Paso(tercero, "aprobar")).StatusCode);

        // La jefatura no tiene permisos de carrera: ve solo lo suyo, con los puntos que va a aprobar.
        var bandeja = await c.Cli(c.Jefe).GetFromJsonAsync<JsonElement>("/carrera/solicitudes/bandeja");
        Assert.True(Assert.Single(bandeja.EnumerateArray()).GetProperty("leCorresponde").GetBoolean());
        var e = await c.Estudio(c.Jefe);
        Assert.True(e.GetProperty("cadena").GetProperty("meCorresponde").GetBoolean());
        Assert.False(e.GetProperty("cadena").GetProperty("puedoResolver").GetBoolean());
        Assert.Equal(13m, e.GetProperty("calculo").GetProperty("puntosNuevos").GetDecimal());

        Assert.Equal(HttpStatusCode.Conflict, (await c.Paso(c.Jefe, "aprobar", new { puntosVistos = 5 })).StatusCode); // el estudio cambio mientras lo veia
        Assert.Equal(HttpStatusCode.OK, (await c.Paso(c.Jefe, "aprobar", new { puntosVistos = 13 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Paso(c.Jefe, "aprobar")).StatusCode); // una sola vez
        Assert.Contains("carrera_paso_por_aprobar", await Avisos(c, c.M.UsuarioResolutor));

        // Con carrera.resolver pero fuera de la cadena: no resuelve ni deniega.
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Cli(tercero).PostAprobarJsonAsync(c.Url("resolver"), new { metodo = "stepup" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Cli(tercero).PostAsJsonAsync(c.Url("denegar"), new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Resolver()).StatusCode);
    }

    [Fact]
    public async Task Recalcular_reinicia_los_pasos()
    {
        var c = await Armar("recalc");
        Assert.Equal(HttpStatusCode.OK, (await c.Paso(c.Jefe, "aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Calcular()).StatusCode);
        Assert.All(await Pasos(c), p => { Assert.Equal(EstadoPasoAprobacion.Pendiente, p.Estado); Assert.Null(p.ResueltoPor); });
        Assert.Equal(HttpStatusCode.Conflict, (await c.Resolver()).StatusCode);
        Assert.Contains("carrera_paso_por_aprobar", await Avisos(c, c.Jefe));

        // Devolver tambien los reinicia.
        Assert.Equal(HttpStatusCode.OK, (await c.Paso(c.Jefe, "aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Cli(c.M.UsuarioAnalista).PostAsJsonAsync(c.Url("devolver"), new { motivo = "Falta algo" })).StatusCode);
        Assert.All(await Pasos(c), p => Assert.Equal(EstadoPasoAprobacion.Pendiente, p.Estado));
    }

    [Fact]
    public async Task Rechazar_un_paso_exige_motivo_y_vuelve_al_estudio()
    {
        var c = await Armar("rech");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Paso(c.Jefe, "rechazar", new { motivo = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Paso(c.Jefe, "rechazar", new { motivo = "El curso no es de su cargo." })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Resolver()).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Paso(c.Jefe, "aprobar")).StatusCode); // antes debe revisarse el estudio
        var pasos = (await c.Estudio(c.M.UsuarioAnalista)).GetProperty("cadena").GetProperty("pasos").EnumerateArray().ToList();
        Assert.Equal("El curso no es de su cargo.", pasos[0].GetProperty("motivo").GetString());
        Assert.Contains("carrera_paso_rechazado", await Avisos(c, c.M.UsuarioAnalista));
        Assert.Equal(HttpStatusCode.OK, (await c.Calcular()).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Paso(c.Jefe, "aprobar")).StatusCode);
    }

    [Fact]
    public async Task Aprobador_que_estudio_no_puede_aprobar()
    {
        var c = await Armar("sod");
        var doble = await c.M.D.UsuarioPoblacion(c.M.Inst, "d@cad-sod.test", c.JefePersona, ("personas", "ver"), ("personas", "ver.todas"), ("carrera", "gestionar"));
        Assert.Equal(HttpStatusCode.OK, (await c.Cli(doble).PostAsJsonAsync(c.Url("estudio/calcular"), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Paso(doble, "aprobar")).StatusCode);
        Assert.Equal(EstadoPasoAprobacion.Pendiente, (await Pasos(c))[0].Estado);
    }

    [Fact]
    public async Task Denegar_no_espera_los_pasos_previos_porque_un_caso_improcedente_no_se_puede_aprobar()
    {
        var c = await Armar("den");
        Assert.Equal(HttpStatusCode.OK, (await c.Cli(c.M.UsuarioResolutor).PostAsJsonAsync(c.Url("denegar"), new { motivo = "No procede" })).StatusCode);
    }

    [Fact]
    public async Task Cambiar_la_configuracion_no_altera_tramites_y_nadie_aprueba_lo_propio()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cad-conf");
        var solicitante = await Persona(d, inst, "cc-1");
        var jefa = await Persona(d, inst, "cc-2");
        var otra = await Persona(d, inst, "cc-3");
        long tipo, curso;
        await using (var db = d.Admin())
        {
            var t = new TipoAprobacion { InstitucionId = inst, Nombre = "Carrera", Activo = true };
            var cu = new Capacitacion { InstitucionId = inst, PersonaId = solicitante, Nombre = "Curso", Modalidad = ModalidadCapacitacion.Participacion, Horas = 8, FechaInicio = new(2026, 1, 1), EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow };
            db.TiposAprobacion.Add(t); db.Capacitaciones.Add(cu);
            await db.SaveChangesAsync();
            (tipo, curso) = (t.Id, cu.Id);
            db.PasosAprobacionTipo.AddRange(
                new PasoAprobacionTipo { InstitucionId = inst, TipoAprobacionId = tipo, Orden = 1, AprobadorPersonaId = solicitante },
                new PasoAprobacionTipo { InstitucionId = inst, TipoAprobacionId = tipo, Orden = 2, AprobadorPersonaId = jefa });
            await db.SaveChangesAsync();
        }
        var cfg = d.Cliente(await d.Usuario(inst, "c@cad-conf.test", permisos: ("carrera", "configurar")), inst);
        var fila = Assert.Single((await cfg.GetFromJsonAsync<JsonElement>("/carrera/parametros/cadenas")).EnumerateArray());
        Assert.Equal(2, fila.GetProperty("niveles").GetInt32());
        Assert.False(fila.GetProperty("ultimoPuedeResolver").GetBoolean());
        await d.UsuarioPoblacion(inst, "j@cad-conf.test", jefa, ("carrera", "resolver"));
        Assert.True((await cfg.GetFromJsonAsync<JsonElement>("/carrera/parametros/cadenas"))[0].GetProperty("ultimoPuedeResolver").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await cfg.PutAsJsonAsync("/carrera/parametros", new { modoActivacion = "SoloHistorico", tipoAprobacionId = tipo })).StatusCode);

        var r = await d.Cliente(await d.UsuarioPoblacion(inst, "s@cad-conf.test", solicitante), inst)
            .PostAsJsonAsync("/carrera/solicitudes", new { tipo = "Ajuste", atestados = new[] { new { tipo = "Capacitacion", id = curso } } });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        await using var adm = d.Admin();
        await adm.PasosAprobacionTipo.Where(p => p.TipoAprobacionId == tipo).ExecuteUpdateAsync(u => u.SetProperty(p => p.AprobadorPersonaId, otra).SetProperty(p => p.Orden, p => p.Orden + 5));
        var pasos = await adm.AprobacionesCarrera.AsNoTracking().Where(a => a.SolicitudId == id).OrderBy(a => a.Orden).ToListAsync();
        Assert.Equal([(1, solicitante, EstadoPasoAprobacion.Omitido), (2, jefa, EstadoPasoAprobacion.Pendiente)], pasos.Select(p => (p.Orden, p.AprobadorPersonaId, p.Estado)).ToArray());
        Assert.True(new EstadoCadenaCarrera(pasos).ListaParaResolver); // el nivel propio se omite; decide el siguiente
    }
}
