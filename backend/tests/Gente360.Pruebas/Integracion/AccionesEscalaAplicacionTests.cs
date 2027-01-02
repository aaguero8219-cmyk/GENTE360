using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Planillas.AumentoEscala;
using Gente360.Infraestructura.Persistencia;
using Gente360.Dominio.Comun;
using Gente360.Pruebas.Planillas;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Inc 38 (§7.4, §10): al quedar aprobada, la accion de escala se aplica atomicamente en los dos esquemas (salario reconocido y,
/// en el traslado, perfil Global + cierre de pluses incompatibles); rechazar/cancelar/cambio de categoria anulan la fila; aprobacion
/// en lote con un solo step-up.
/// </summary>
public class AccionesEscalaAplicacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode esperado)
    {
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode}: {texto}");
        return JsonDocument.Parse(texto).RootElement.Clone();
    }

    private static async Task<Dictionary<long, long>> GenerarYEnviar(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m, bool enviar = true)
    {
        var r = await s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(m.Inst,
            g => g.GenerarAsync(m.Inst, m.Escala2, m.EscalaCreadaPor, CancellationToken.None));
        Assert.Equal(4, r.Generadas);
        Dictionary<long, long> porPersona;
        await using (var db = m.D.Admin())
            porPersona = await db.SolicitudesAccionPersonal.AsNoTracking()
                .Where(x => x.InstitucionId == m.Inst && x.EscalaNumero == 2).ToDictionaryAsync(x => x.PersonaId, x => x.Id);
        if (enviar)
        {
            var env = await Json(await m.D.Cliente(m.Calc, m.Inst).PostAsJsonAsync("/acciones-personal/enviar",
                new { ids = porPersona.Values.ToArray() }), HttpStatusCode.OK);
            Assert.Equal(4, env.GetProperty("enviadas").GetArrayLength());
        }
        return porPersona;
    }

    private static Task<HttpResponseMessage> Aprobar(SemillaAumentoEscala.Mundo m, long usuario, long id) =>
        m.D.Cliente(usuario, m.Inst).PostAprobarAsync($"/acciones-personal/{id}/aprobar");

    private static Task<HttpResponseMessage> Lote(SemillaAumentoEscala.Mundo m, long usuario, IEnumerable<long> ids, bool stepUp = true) =>
        stepUp
            ? m.D.Cliente(usuario, m.Inst).PostAprobarJsonAsync("/acciones-personal/aprobar-lote", new { ids = ids.ToArray() })
            : m.D.Cliente(usuario, m.Inst).PostAsJsonAsync("/acciones-personal/aprobar-lote", new { ids = ids.ToArray() });

    private static async Task AprobarTodas(SemillaAumentoEscala.Mundo m, IEnumerable<long> ids)
    {
        foreach (var id in ids)
        {
            await Json(await Aprobar(m, m.Jefa.UsuarioId, id), HttpStatusCode.OK);
            await Json(await Aprobar(m, m.Rh.UsuarioId, id), HttpStatusCode.OK);
        }
    }

    private static Task<SalarioBase?> Base(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m, long nombramientoId, DateOnly fecha) =>
        s.EnAlcance<ISalarioReconocido, SalarioBase?>(m.Inst, l => l.BaseAsync(m.Inst, nombramientoId, fecha, CancellationToken.None));

    /// <summary>Escalar con el rol administrador (sin RLS); null si no hay fila o es NULL.</summary>
    private async Task<object?> Valor(string sql, params (string, object)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
        var r = await cmd.ExecuteScalarAsync();
        return r is DBNull ? null : r;
    }

    private async Task<string?> Estado(long accion) =>
        (string?)await Valor("SELECT estado FROM solicitud_accion_personal WHERE id = @id", ("id", accion));

    private async Task<object?> Fila(long accion, string columna) =>
        await Valor($"SELECT {columna} FROM planilla.salario_reconocido WHERE accion_id = @a ORDER BY id DESC LIMIT 1", ("a", accion));

    /// <summary>Accion de movimiento normal (no salarial) EnAprobacion con cadena de un paso (Jefa), propuesta por el Admin.</summary>
    internal static async Task<long> AccionMovimiento(SemillaAumentoEscala.Mundo m, long personaId, ClaseMovimiento clase, long plazaDestino, DateOnly fecha)
    {
        await using var db = m.D.Admin();
        var aprob = new TipoAprobacion { InstitucionId = m.Inst, Nombre = "Cadena " + Guid.NewGuid().ToString("N")[..8] };
        db.TiposAprobacion.Add(aprob);
        await db.SaveChangesAsync();
        db.PasosAprobacionTipo.Add(new PasoAprobacionTipo { InstitucionId = m.Inst, TipoAprobacionId = aprob.Id, Orden = 1, AprobadorPersonaId = m.Jefa.PersonaId });
        var tipo = new TipoAccionPersonal
        {
            InstitucionId = m.Inst, Nombre = clase.ToString(), Codigo = "MV-" + Guid.NewGuid().ToString("N")[..8], Clase = clase,
            TipoAprobacionId = aprob.Id, Activo = true,
        };
        db.TiposAccionPersonal.Add(tipo);
        await db.SaveChangesAsync();
        var s = new SolicitudAccionPersonal
        {
            InstitucionId = m.Inst, PersonaId = personaId, TipoAccionPersonalId = tipo.Id, Puesto = "Analista", Clase = "Profesional",
            Jornada = "Completa", Condicion = Condicion.Propiedad, FechaEfectiva = fecha, Estado = EstadoSolicitudAccion.EnAprobacion,
            NivelActual = 1, SolicitadoPor = m.Admin, FechaCreacion = DateTimeOffset.UtcNow, PlazaIdDestino = plazaDestino,
        };
        db.SolicitudesAccionPersonal.Add(s);
        await db.SaveChangesAsync();
        db.AprobacionesAccion.Add(new AprobacionAccion
        {
            InstitucionId = m.Inst, SolicitudId = s.Id, Orden = 1, AprobadorPersonaId = m.Jefa.PersonaId, Estado = EstadoPasoAprobacion.Pendiente,
        });
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static Dictionary<long, JsonElement> PorId(JsonElement lote) =>
        lote.GetProperty("resultados").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetInt64());

    [Fact]
    public async Task caso_diez_de_punta_a_punta()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);

        var antes = new List<decimal?>();
        foreach (var p in m.Personas) antes.Add((await Base(s, m, p.NombramientoId, SemillaAumentoEscala.A2))?.Monto);
        Assert.Equal(new decimal?[] { 800000m, 800000m, 800000m, 1000000m }, antes);
        var nombramientosAntes = (long)(await Valor("SELECT count(*) FROM nombramiento WHERE institucion_id = @i", ("i", m.Inst)))!;

        await AprobarTodas(m, acc.Values);

        foreach (var id in acc.Values) Assert.Equal("Aprobada", await Estado(id));
        var b1 = await Base(s, m, m.P1.NombramientoId, SemillaAumentoEscala.A2);
        Assert.Equal((840000m, EsquemaSalarial.Compuesto), (b1!.Monto, b1.Esquema));
        var b2 = await Base(s, m, m.P2.NombramientoId, SemillaAumentoEscala.A2);
        Assert.Equal((1050000m, EsquemaSalarial.Global), (b2!.Monto, b2.Esquema));
        var b3 = await Base(s, m, m.P3.NombramientoId, SemillaAumentoEscala.A2);
        Assert.Equal((800000m, EsquemaSalarial.Compuesto), (b3!.Monto, b3.Esquema));
        var b4 = await Base(s, m, m.P4.NombramientoId, SemillaAumentoEscala.A2);
        Assert.Equal((1050000m, EsquemaSalarial.Global), (b4!.Monto, b4.Esquema));

        foreach (var c in m.P1.Componentes)
            Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", c.Id)));
        Assert.Equal(SemillaAumentoEscala.A2,
            await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE id = @id", ("id", m.P2.PerfilId!.Value)) is DateOnly d ? d : default);
        await using (var cn = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await cn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"SELECT vigente_desde, vigente_hasta, estado, propuesto_por, resuelto_por, respaldo
                FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", cn);
            cmd.Parameters.AddWithValue("p", m.P2.Id);
            await using var rd = await cmd.ExecuteReaderAsync();
            Assert.True(await rd.ReadAsync());
            Assert.Equal(SemillaAumentoEscala.A2, rd.GetFieldValue<DateOnly>(0));
            Assert.True(rd.IsDBNull(1));
            Assert.Equal("Aprobado", rd.GetString(2));
            Assert.Equal(m.Calc, rd.GetInt64(3));
            Assert.Equal(m.Rh.UsuarioId, rd.GetInt64(4));
            Assert.Equal("Acci\u00f3n de personal AP-" + acc[m.P2.Id], rd.GetString(5));
            Assert.False(await rd.ReadAsync());
        }
        var c200 = m.P2.Componentes.Single(c => c.Monto == SemillaAumentoEscala.PlusPersona2SinGlobal);
        var c20 = m.P2.Componentes.Single(c => c.Monto == SemillaAumentoEscala.PlusPersona2ConGlobal);
        Assert.Equal(SemillaAumentoEscala.A2,
            await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", c200.Id)) is DateOnly h ? h : default);
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", c20.Id)));

        Assert.Equal(0L, await Valor("SELECT count(*) FROM solicitud_accion_personal WHERE institucion_id = @i AND nombramiento_resultante_id IS NOT NULL",
            ("i", m.Inst)));
        Assert.Equal(nombramientosAntes, await Valor("SELECT count(*) FROM nombramiento WHERE institucion_id = @i", ("i", m.Inst)));
        foreach (var id in acc.Values) Assert.NotNull(await Fila(id, "aplicado_en"));
    }

    [Fact]
    public async Task quien_envio_no_aprueba()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];
        // Calc (quien envio) queda ligado a una persona que esta en el nivel actual de la cadena de la accion.
        long persona;
        await using (var db = m.D.Admin())
        {
            var p = new Persona
            {
                InstitucionId = m.Inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "8" + Guid.NewGuid().ToString("N")[..9],
                Nombre = "Calc", PrimerApellido = "Escala", Estado = EstadoPersona.Activo, FechaIngreso = new DateOnly(2020, 1, 1),
                FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;
        }
        await Valor("UPDATE usuario SET persona_id = @p WHERE id = @u", ("p", persona), ("u", m.Calc));
        await Valor("UPDATE aprobacion_accion SET aprobador_persona_id = @p WHERE solicitud_id = @s AND orden = 1", ("p", persona), ("s", id));

        var r = await Aprobar(m, m.Calc, id);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var lote = PorId(await Json(await Lote(m, m.Calc, [id]), HttpStatusCode.OK));
        Assert.Equal("misma_persona", lote[id].GetProperty("codigo").GetString());
        Assert.Equal("EnAprobacion", await Estado(id));
    }

    [Fact]
    public async Task traslado_con_plus_que_empieza_en_la_fecha_queda_pendiente_sin_escribir()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P2.Id];
        // Plus incompatible con el global aprobado desde A2: no se puede cerrar en A2.
        var (plus, _) = await s.Insumos.Plus(m.Entorno, conVersion: true, permiteGlobal: false);
        var nuevo = await s.Insumos.Escalar<long>(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, monto, respaldo,
                vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
            VALUES (@i, @p, @pl, 1, 5000, 'Acuerdo', @d, 'Aprobado', @u, now(), @r, now()) RETURNING id",
            ("i", m.Inst), ("p", m.P2.Id), ("pl", plus), ("d", SemillaAumentoEscala.A2), ("u", m.Calc), ("r", m.Rev));

        await Json(await Aprobar(m, m.Jefa.UsuarioId, id), HttpStatusCode.OK);
        var r = await Json(await Aprobar(m, m.Rh.UsuarioId, id), HttpStatusCode.OK);
        Assert.Equal("FirmadaPendienteAplicar", r.GetProperty("solicitud").GetProperty("estado").GetString());
        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("solicitud").GetProperty("motivoRechazo").GetString()));
        Assert.Null(await Fila(id, "aplicado_en"));
        Assert.Equal(1L, await Valor("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id)));
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id)));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p AND vigente_hasta IS NOT NULL", ("p", m.P2.Id)));

        // Se corrige afuera (el plus se registro con una fecha equivocada) y se reintenta con Aplicar.
        await using (var cn = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await cn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"SET session_replication_role = replica;
                UPDATE planilla.componente_persona SET vigente_desde = '2027-03-01' WHERE id = @id;
                SET session_replication_role = origin;", cn);
            cmd.Parameters.AddWithValue("id", nuevo);
            await cmd.ExecuteNonQueryAsync();
        }
        var ap = await Json(await m.D.Cliente(m.Admin, m.Inst).PostAsync($"/acciones-personal/{id}/aplicar", null), HttpStatusCode.OK);
        Assert.Equal("Aprobada", ap.GetProperty("solicitud").GetProperty("estado").GetString());
        Assert.NotNull(await Fila(id, "aplicado_en"));
        Assert.Equal(SemillaAumentoEscala.A2,
            await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", nuevo)) is DateOnly h ? h : default);
    }

    [Fact]
    public async Task rechazar_anula_la_fila_y_se_puede_regenerar()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];

        await Json(await m.D.Cliente(m.Jefa.UsuarioId, m.Inst).PostAsJsonAsync($"/acciones-personal/{id}/rechazar", new { motivo = "No procede" }),
            HttpStatusCode.OK);
        Assert.Equal("Rechazada", await Estado(id));
        Assert.NotNull(await Fila(id, "anulado_en"));

        var r = await s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(m.Inst,
            g => g.GenerarAsync(m.Inst, m.Escala2, m.EscalaCreadaPor, CancellationToken.None));
        Assert.Equal(1, r.Generadas);
        Assert.Equal(800000m, (await Base(s, m, m.P1.NombramientoId, SemillaAumentoEscala.A2))!.Monto);
    }

    [Fact]
    public async Task ascenso_con_accion_pendiente_la_cancela_y_anula_su_fila()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var escalaP1 = acc[m.P1.Id];

        var plazaD = await s.Plaza(m, m.CategoriaD);
        var ascenso = await AccionMovimiento(m, m.P1.Id, ClaseMovimiento.Ascenso, plazaD, SemillaAumentoEscala.A2);
        var r = await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.Equal("Aprobada", r.GetProperty("solicitud").GetProperty("estado").GetString());
        var nuevoNomb = r.GetProperty("solicitud").GetProperty("nombramientoResultanteId").GetInt64();

        Assert.Equal("Cancelada", await Estado(escalaP1));
        Assert.Equal("La persona cambi\u00f3 de categor\u00eda salarial; la acci\u00f3n se anul\u00f3.",
            await Valor("SELECT motivo_rechazo FROM solicitud_accion_personal WHERE id = @id", ("id", escalaP1)));
        Assert.NotNull(await Fila(escalaP1, "anulado_en"));
        Assert.Equal(SemillaAumentoEscala.BaseD2, (await Base(s, m, nuevoNomb, SemillaAumentoEscala.A2))!.Monto);

        // Un traslado en la misma categoria no cancela la accion de escala; al aprobarse se aplica.
        var plazaC = await s.Plaza(m, m.CategoriaC);
        var traslado = await AccionMovimiento(m, m.P4.Id, ClaseMovimiento.Traslado, plazaC, SemillaAumentoEscala.A2);
        var t = await Json(await Aprobar(m, m.Jefa.UsuarioId, traslado), HttpStatusCode.OK);
        Assert.Equal("Aprobada", t.GetProperty("solicitud").GetProperty("estado").GetString());
        var escalaP4 = acc[m.P4.Id];
        Assert.Equal("EnAprobacion", await Estado(escalaP4));
        await AprobarTodas(m, [escalaP4]);
        Assert.Equal("Aprobada", await Estado(escalaP4));
        var nombP4 = t.GetProperty("solicitud").GetProperty("nombramientoResultanteId").GetInt64();
        Assert.Equal(SemillaAumentoEscala.GlobalC2, (await Base(s, m, nombP4, SemillaAumentoEscala.A2))!.Monto);
    }

    // ----- Decision del usuario (2026-12-31): un cambio de categoria POSTERIOR a rige_desde no anula el aumento (tramo ganado) -----

    [Fact]
    public async Task ascenso_posterior_a_rige_con_accion_pendiente_la_conserva_y_se_aplica()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var escalaP1 = acc[m.P1.Id];
        var cambio = SemillaAumentoEscala.A2.AddDays(30);

        var ascenso = await AccionMovimiento(m, m.P1.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), cambio);
        var r = await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.Equal("Aprobada", r.GetProperty("solicitud").GetProperty("estado").GetString());
        var nuevoNomb = r.GetProperty("solicitud").GetProperty("nombramientoResultanteId").GetInt64();

        // La accion de escala sigue viva y su fila no se anulo.
        Assert.Equal("EnAprobacion", await Estado(escalaP1));
        Assert.Null(await Fila(escalaP1, "anulado_en"));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM bitacora WHERE entidad_id = @id AND accion = 'accion_personal_cancelada'",
            ("id", escalaP1.ToString())));

        // Se firma y se aplica: el tramo [rige, cambio) cuenta; desde el cambio rige la categoria nueva.
        await AprobarTodas(m, [escalaP1]);
        Assert.Equal("Aprobada", await Estado(escalaP1));
        Assert.NotNull(await Fila(escalaP1, "aplicado_en"));
        Assert.Null(await Fila(escalaP1, "anulado_en"));
        Assert.Equal(SemillaAumentoEscala.BaseC2, (await Base(s, m, m.P1.NombramientoId, SemillaAumentoEscala.A2))!.Monto);
        Assert.Equal(SemillaAumentoEscala.BaseC2, (await Base(s, m, m.P1.NombramientoId, cambio.AddDays(-1)))!.Monto);
        Assert.Null(await Base(s, m, m.P1.NombramientoId, cambio));
        var enD = await Base(s, m, nuevoNomb, cambio);
        Assert.Equal((SemillaAumentoEscala.BaseD2, OrigenSalarioReconocido.EscalaDePartida, m.CategoriaD), (enD!.Monto, enD.Origen, enD.CategoriaSalarialId));
    }

    [Fact]
    public async Task ascenso_posterior_a_rige_no_anula_la_fila_ya_aplicada()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var escalaP1 = acc[m.P1.Id];
        await AprobarTodas(m, [escalaP1]);
        Assert.NotNull(await Fila(escalaP1, "aplicado_en"));
        var cambio = SemillaAumentoEscala.A2.AddDays(30);

        var ascenso = await AccionMovimiento(m, m.P1.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), cambio);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);

        Assert.Equal("Aprobada", await Estado(escalaP1));
        Assert.NotNull(await Fila(escalaP1, "aplicado_en"));
        Assert.Null(await Fila(escalaP1, "anulado_en"));
        Assert.Equal(SemillaAumentoEscala.BaseC2, (await Base(s, m, m.P1.NombramientoId, cambio.AddDays(-1)))!.Monto);
        Assert.Null(await Base(s, m, m.P1.NombramientoId, cambio));
    }

    [Fact]
    public async Task ascenso_al_dia_siguiente_de_rige_conserva_un_tramo_de_un_dia()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var escalaP1 = acc[m.P1.Id];
        var cambio = SemillaAumentoEscala.A2.AddDays(1);

        var ascenso = await AccionMovimiento(m, m.P1.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), cambio);
        var r = await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        var nuevoNomb = r.GetProperty("solicitud").GetProperty("nombramientoResultanteId").GetInt64();
        Assert.Equal("EnAprobacion", await Estado(escalaP1));
        Assert.Null(await Fila(escalaP1, "anulado_en"));

        await AprobarTodas(m, [escalaP1]);
        Assert.Equal("Aprobada", await Estado(escalaP1));
        Assert.NotNull(await Fila(escalaP1, "aplicado_en"));
        // Tramo de un dia: [A2, A2+1).
        Assert.Equal(SemillaAumentoEscala.BaseC2, (await Base(s, m, m.P1.NombramientoId, SemillaAumentoEscala.A2))!.Monto);
        Assert.Null(await Base(s, m, m.P1.NombramientoId, cambio));
        Assert.Null(await Base(s, m, nuevoNomb, SemillaAumentoEscala.A2));
        Assert.Equal(SemillaAumentoEscala.BaseD2, (await Base(s, m, nuevoNomb, cambio))!.Monto);
    }

    // ----- Decision del usuario (2026-12-31, opcion a): el traslado a Global se ACOTA al tramo ganado -----

    /// <summary>
    /// Estado final exigido, igual en los dos ordenes: perfil Global solo en [A2, fin); desde fin, continuacion del perfil
    /// Compuesto anterior (mismos datos y resolutores) y de los pluses que cerro el traslado; la fila marca restituido_desde.
    /// </summary>
    private async Task TrasladoAcotado(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m, long accion, long ascenso, DateOnly fin,
        bool conflictoPlus = false, long? nuevoNombramiento = null)
    {
        var p = m.P2.Id;
        var perfiles = new List<(string Esquema, DateOnly Desde, DateOnly? Hasta, long Propone, long? Resuelve)>();
        await using (var cn = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await cn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"SELECT esquema, vigente_desde, vigente_hasta, propuesto_por, resuelto_por
                FROM planilla.perfil_pago WHERE persona_id = @p AND estado = 'Aprobado' ORDER BY vigente_desde", cn);
            cmd.Parameters.AddWithValue("p", p);
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync())
                perfiles.Add((rd.GetString(0), rd.GetFieldValue<DateOnly>(1), rd.IsDBNull(2) ? null : rd.GetFieldValue<DateOnly>(2), rd.GetInt64(3),
                    rd.IsDBNull(4) ? null : rd.GetInt64(4)));
        }
        Assert.Equal(3, perfiles.Count);
        Assert.Equal(("Compuesto", (DateOnly?)SemillaAumentoEscala.A2), (perfiles[0].Esquema, perfiles[0].Hasta));
        Assert.Equal(("Global", SemillaAumentoEscala.A2, (DateOnly?)fin), (perfiles[1].Esquema, perfiles[1].Desde, perfiles[1].Hasta));
        Assert.Equal(("Compuesto", fin, (DateOnly?)null), (perfiles[2].Esquema, perfiles[2].Desde, perfiles[2].Hasta));
        Assert.Equal((perfiles[0].Propone, perfiles[0].Resuelve), (perfiles[2].Propone, perfiles[2].Resuelve));

        var c200 = m.P2.Componentes.Single(c => c.Monto == SemillaAumentoEscala.PlusPersona2SinGlobal);
        var c20 = m.P2.Componentes.Single(c => c.Monto == SemillaAumentoEscala.PlusPersona2ConGlobal);
        Assert.Equal(SemillaAumentoEscala.A2,
            await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", c200.Id)) is DateOnly h ? h : default);
        Assert.Equal(conflictoPlus ? 0L : 1L, await Valor(@"SELECT count(*) FROM planilla.componente_persona c JOIN planilla.componente_persona o ON o.id = @o
            WHERE c.persona_id = @p AND c.plus_id = o.plus_id AND c.vigente_desde = @f AND c.vigente_hasta IS NULL AND c.estado = 'Aprobado'
              AND c.cantidad = o.cantidad AND c.monto = o.monto AND c.propuesto_por = o.propuesto_por AND c.resuelto_por = o.resuelto_por",
            ("o", c200.Id), ("p", p), ("f", fin)));
        // El compatible nunca se cerro: sigue abierto y sin continuacion.
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", c20.Id)));
        Assert.Equal(1L, await Valor("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p AND plus_id = @pl",
            ("p", p), ("pl", c20.PlusId)));

        Assert.Equal(fin, await Fila(accion, "restituido_desde") is DateOnly r ? r : default);
        Assert.Equal(1L, await Valor("SELECT count(*) FROM bitacora WHERE entidad_id = @id AND accion = 'accion_personal_traslado_acotado'",
            ("id", accion.ToString())));

        var viejo = m.P2.NombramientoId;
        var nuevo = nuevoNombramiento
            ?? (long)(await Valor("SELECT nombramiento_resultante_id FROM solicitud_accion_personal WHERE id = @id", ("id", ascenso)))!;
        var dentro = await Base(s, m, viejo, SemillaAumentoEscala.A2);
        Assert.Equal((SemillaAumentoEscala.GlobalC2, EsquemaSalarial.Global), (dentro!.Monto, dentro.Esquema));
        Assert.Equal(SemillaAumentoEscala.GlobalC2, (await Base(s, m, viejo, fin.AddDays(-1)))!.Monto);
        Assert.Null(await Base(s, m, viejo, fin));
        var fuera = await Base(s, m, nuevo, fin);
        Assert.Equal((SemillaAumentoEscala.BaseD2, EsquemaSalarial.Compuesto), (fuera!.Monto, fuera.Esquema));
    }

    [Fact]
    public async Task traslado_aplicado_despues_de_un_ascenso_posterior_se_acota_al_tramo()
    {
        // Orden 1: el ascenso ya esta registrado cuando se aplica el traslado.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P2.Id];
        var fin = SemillaAumentoEscala.A2.AddDays(30);
        var ascenso = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), fin);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.Equal("EnAprobacion", await Estado(id));

        await AprobarTodas(m, [id]);
        Assert.Equal("Aprobada", await Estado(id));
        await TrasladoAcotado(s, m, id, ascenso, fin);

        // Re-aplicar no escribe de nuevo.
        var otra = await s.EnAlcance<ISolicitudAccionPersonalRepositorio, ResultadoResolucionAccion>(m.Inst,
            r => r.ReaplicarNombramientoAsync(m.Inst, id, m.Admin, CancellationToken.None));
        Assert.NotEqual(ResultadoResolucionAccion.Resuelta, otra);
        await TrasladoAcotado(s, m, id, ascenso, fin);
    }

    [Fact]
    public async Task ascenso_posterior_a_un_traslado_aplicado_lo_acota_al_tramo()
    {
        // Orden 2: el traslado ya esta aplicado (Global abierto) y luego se aplica el ascenso.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P2.Id];
        await AprobarTodas(m, [id]);
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)));
        var fin = SemillaAumentoEscala.A2.AddDays(30);
        var ascenso = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), fin);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(ascenso));
        await TrasladoAcotado(s, m, id, ascenso, fin);

        // Idempotente: un segundo cambio de categoria no vuelve a acotar ni a restituir.
        var otro = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaC), fin.AddDays(30));
        await Json(await Aprobar(m, m.Jefa.UsuarioId, otro), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(otro));
        await TrasladoAcotado(s, m, id, ascenso, fin);
    }

    [Fact]
    public async Task conflicto_al_restituir_no_pisa_lo_registrado_y_deja_constancia()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P2.Id];
        await AprobarTodas(m, [id]);
        var fin = SemillaAumentoEscala.A2.AddDays(30);
        // Registrado a mano despues del traslado: el mismo plus cerrado, aprobado desde fin+10 (se traslapa con la continuacion).
        var c200 = m.P2.Componentes.Single(c => c.Monto == SemillaAumentoEscala.PlusPersona2SinGlobal);
        var manual = await s.Insumos.Escalar<long>(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, monto, respaldo,
                vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
            VALUES (@i, @p, @pl, 1, 7000, 'Acuerdo', @d, 'Aprobado', @u, now(), @r, now()) RETURNING id",
            ("i", m.Inst), ("p", m.P2.Id), ("pl", c200.PlusId), ("d", fin.AddDays(10)), ("u", m.Calc), ("r", m.Rev));

        var ascenso = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), fin);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(ascenso));

        // El perfil se acota y se restituye; el plus en conflicto no: lo registrado queda intacto y hay constancia con ids.
        await TrasladoAcotado(s, m, id, ascenso, fin, conflictoPlus: true);
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", manual)));
        Assert.Equal(fin.AddDays(10), await Valor("SELECT vigente_desde FROM planilla.componente_persona WHERE id = @id", ("id", manual)) is DateOnly d ? d : default);
        var constancia = (string?)await Valor(@"SELECT valor_nuevo FROM bitacora WHERE entidad_id = @id AND accion = 'accion_personal_traslado_acotado'",
            ("id", id.ToString()));
        Assert.Contains(c200.Id.ToString(), constancia);
        Assert.Contains("componente_traslapado", constancia);
        Assert.DoesNotContain("7000", constancia);
        Assert.DoesNotContain("200000", constancia);
    }

    private async Task<string?> Constancia(long accion, string bitacora = "accion_personal_traslado_acotado") =>
        (string?)await Valor("SELECT string_agg(valor_nuevo, '|') FROM bitacora WHERE entidad_id = @id AND accion = @a",
            ("id", accion.ToString()), ("a", bitacora));

    private async Task<long> Cuenta(string sql, params (string, object)[] ps) => (long)(await Valor(sql, ps))!;

    [Fact]
    public async Task global_cerrado_a_mano_despues_de_fin_no_restituye_pluses_incompatibles()
    {
        // Revision I-1: RH cerro a mano el Global en fin+10 (perfil Compuesto aprobado desde ahi); luego se aplica el ascenso en fin.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P2.Id];
        await AprobarTodas(m, [id]);
        var fin = SemillaAumentoEscala.A2.AddDays(30);
        var manual = fin.AddDays(10);
        await s.Insumos.Escalar<long>(@"UPDATE planilla.perfil_pago SET vigente_hasta = @d WHERE persona_id = @p AND esquema = 'Global' RETURNING id",
            ("d", manual), ("p", m.P2.Id));
        await s.Insumos.Escalar<long>(@"INSERT INTO planilla.perfil_pago (institucion_id, persona_id, esquema, respaldo, vigente_desde, estado,
                propuesto_por, propuesto_en, resuelto_por, resuelto_en)
            VALUES (@i, @p, 'Compuesto', 'Acuerdo', @d, 'Aprobado', @u, now(), @r, now()) RETURNING id",
            ("i", m.Inst), ("p", m.P2.Id), ("d", manual), ("u", m.Calc), ("r", m.Rev));

        var ascenso = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), fin);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(ascenso));

        var c200 = m.P2.Componentes.Single(c => c.Monto == SemillaAumentoEscala.PlusPersona2SinGlobal);
        Assert.Equal(manual, await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)) is DateOnly g ? g : default);
        Assert.Equal(0L, await Cuenta("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p AND plus_id = @pl AND vigente_desde > @d",
            ("p", m.P2.Id), ("pl", c200.PlusId), ("d", SemillaAumentoEscala.A2)));
        Assert.Equal(1L, await Cuenta("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p AND vigente_desde >= @d", ("p", m.P2.Id), ("d", fin)));
        var constancia = await Constancia(id);
        Assert.Contains("componente_choca_con_global", constancia);
        Assert.Contains("perfil_global_modificado", constancia);
        Assert.Contains(c200.Id.ToString(), constancia);
        Assert.DoesNotContain("200000", constancia);
    }

    [Fact]
    public async Task resolutor_ligado_a_la_persona_no_tumba_el_ascenso_y_deja_constancia()
    {
        // Revision I-2: quien resolvio el perfil y el plus originales (Rev) queda ligado a la persona despues del traslado.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P2.Id];
        await AprobarTodas(m, [id]);
        await s.Insumos.Escalar<long>("UPDATE usuario SET persona_id = @p WHERE id = @u RETURNING id", ("p", m.P2.Id), ("u", m.Rev));
        var fin = SemillaAumentoEscala.A2.AddDays(30);

        var ascenso = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), fin);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(ascenso));

        // El Global se acota (lo resolvio el ultimo firmante); las continuaciones resueltas por Rev no se crean.
        Assert.Equal(fin, await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)) is DateOnly g ? g : default);
        Assert.Equal(0L, await Cuenta("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p AND vigente_desde >= @d", ("p", m.P2.Id), ("d", fin)));
        Assert.Equal(0L, await Cuenta("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p AND vigente_desde >= @d", ("p", m.P2.Id), ("d", fin)));
        Assert.Equal(fin, await Fila(id, "restituido_desde") is DateOnly r ? r : default);
        var constancia = await Constancia(id);
        Assert.Contains("resolutor_es_la_persona", constancia);
        Assert.DoesNotContain("200000", constancia);
    }

    private static async Task<(ResultadoNombramiento, Nombramiento?)> Alta(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m, long personaId,
        long plazaId, DateOnly desde) =>
        await s.EnAlcance<INombramientoRepositorio, (ResultadoNombramiento, Nombramiento?)>(m.Inst, r => r.CrearAsync(m.Inst, m.Admin, new Nombramiento
        {
            PersonaId = personaId, Puesto = "Analista", Clase = "Profesional", Jornada = "Completa", Condicion = Condicion.Propiedad,
            PlazaId = plazaId, VigenciaDesde = desde,
        }, CancellationToken.None));

    [Fact]
    public async Task alta_directa_en_otra_categoria_acota_el_traslado_aplicado_en_los_dos_ordenes()
    {
        // Revision I-3: el cambio de categoria entra por alta directa contigua a un nombramiento cerrado (sin accion de personal).
        await using var s = new SemillaAumentoEscala(pg);
        var fin = SemillaAumentoEscala.A2.AddDays(30);

        // Orden 2: traslado aplicado, luego cierre + alta.
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P2.Id];
        await AprobarTodas(m, [id]);
        await s.Cerrar(m, m.P2.NombramientoId, fin);
        var (r, nuevo) = await Alta(s, m, m.P2.Id, await s.Plaza(m, m.CategoriaD), fin);
        Assert.Equal(ResultadoNombramiento.Creado, r);
        await TrasladoAcotado(s, m, id, 0, fin, nuevoNombramiento: nuevo!.Id);

        // Orden 1: cierre + alta, luego se aplica el traslado.
        var m2 = await s.Crear();
        var id2 = (await GenerarYEnviar(s, m2))[m2.P2.Id];
        await s.Cerrar(m2, m2.P2.NombramientoId, fin);
        var (r2, nuevo2) = await Alta(s, m2, m2.P2.Id, await s.Plaza(m2, m2.CategoriaD), fin);
        Assert.Equal(ResultadoNombramiento.Creado, r2);
        await AprobarTodas(m2, [id2]);
        Assert.Equal("Aprobada", await Estado(id2));
        await TrasladoAcotado(s, m2, id2, 0, fin, nuevoNombramiento: nuevo2!.Id);
    }

    [Fact]
    public async Task un_cambio_de_categoria_omitido_se_acota_en_su_fecha_con_el_movimiento_siguiente()
    {
        // Revision I-3: el alta contigua entro sin barrido (p. ej. dato previo); el siguiente movimiento acota en la fecha derivada.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P2.Id];
        await AprobarTodas(m, [id]);
        var fin = SemillaAumentoEscala.A2.AddDays(30);
        var nuevo = await s.Trasladar(m, m.P2.Id, m.P2.NombramientoId, await s.Plaza(m, m.CategoriaD), fin);
        Assert.Null(await Fila(id, "restituido_desde"));

        var otro = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Traslado, await s.Plaza(m, m.CategoriaD), fin.AddDays(60));
        await Json(await Aprobar(m, m.Jefa.UsuarioId, otro), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(otro));
        await TrasladoAcotado(s, m, id, 0, fin, nuevoNombramiento: nuevo);
    }

    // ----- Decision del usuario (2027-01-01): traslado YA aplicado + cambio de categoria en o antes de rige => se REVIERTE -----

    private async Task<List<DatoFaltante>> Avisos(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m, long persona) =>
        (await s.EnAlcance<IReporteDatosFaltantes, IReadOnlyList<DatoFaltante>>(m.Inst,
            r => r.GenerarAsync(m.Inst, SemillaAumentoEscala.A2, CancellationToken.None)))
        .Where(d => d.Codigo == "traslado_global_otra_categoria" && d.PersonaId == persona).ToList();

    /// <summary>
    /// Estado final de la reversion completa (igual al del orden inverso, donde el traslado se anula antes de aplicarse): el Global
    /// del traslado Anulado (no rige en ninguna fecha); desde A2 rigen el perfil Compuesto anterior y el plus incompatible con
    /// filas de continuacion (mismos datos y resolutores); la fila anulada con su motivo y la accion Aprobada; sin aviso.
    /// </summary>
    private async Task TrasladoRevertido(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m, long accion, long nuevoNombramiento,
        decimal baseEsperada = SemillaAumentoEscala.BaseD1)
    {
        var p = m.P2.Id;
        var a2 = SemillaAumentoEscala.A2;
        Assert.Equal("Anulado", await Valor("SELECT estado FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", p)));
        var motivoGlobal = (string)(await Valor("SELECT motivo_anulacion FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", p)))!;
        Assert.Contains("AP-" + accion, motivoGlobal);
        Assert.Equal(0L, await Cuenta("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global' AND estado = 'Aprobado'", ("p", p)));
        // Perfil: el anterior hasta A2 y su continuacion desde A2, sin hueco ni traslape.
        Assert.Equal(1L, await Cuenta(@"SELECT count(*) FROM planilla.perfil_pago c JOIN planilla.perfil_pago o
                ON o.persona_id = c.persona_id AND o.esquema = 'Compuesto' AND o.estado = 'Aprobado' AND o.vigente_hasta = @a
            WHERE c.persona_id = @p AND c.esquema = 'Compuesto' AND c.estado = 'Aprobado' AND c.vigente_desde = @a AND c.vigente_hasta IS NULL
              AND c.propuesto_por = o.propuesto_por AND c.resuelto_por = o.resuelto_por", ("p", p), ("a", a2)));
        var c200 = m.P2.Componentes.Single(c => c.Monto == SemillaAumentoEscala.PlusPersona2SinGlobal);
        Assert.Equal(1L, await Cuenta(@"SELECT count(*) FROM planilla.componente_persona c JOIN planilla.componente_persona o ON o.id = @o
            WHERE c.persona_id = @p AND c.plus_id = o.plus_id AND c.vigente_desde = @a AND c.vigente_hasta IS NULL AND c.estado = 'Aprobado'
              AND c.cantidad = o.cantidad AND c.monto = o.monto AND c.propuesto_por = o.propuesto_por AND c.resuelto_por = o.resuelto_por
              AND o.vigente_hasta = @a", ("o", c200.Id), ("p", p), ("a", a2)));
        var c20 = m.P2.Componentes.Single(c => c.Monto == SemillaAumentoEscala.PlusPersona2ConGlobal);
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", c20.Id)));
        // Fila anulada con motivo; la accion sigue Aprobada.
        Assert.NotNull(await Fila(accion, "aplicado_en"));
        Assert.NotNull(await Fila(accion, "anulado_en"));
        Assert.Equal(AplicacionSalarioReconocido.MotivoReversion, await Fila(accion, "motivo_anulacion"));
        Assert.Equal("Aprobada", await Estado(accion));
        var constancia = await Constancia(accion, "accion_personal_salario_revertido");
        Assert.Equal(1, constancia!.Split('|').Length);
        Assert.Contains("nombramientoEnRigeId\":" + nuevoNombramiento, constancia);
        Assert.DoesNotContain("1050000", constancia);
        Assert.DoesNotContain("200000", constancia);
        // BaseAsync: en la categoria nueva, su escala de partida (la vigente al entrar) con esquema Compuesto; nunca el monto del traslado.
        var base2 = await Base(s, m, nuevoNombramiento, a2);
        Assert.Equal((baseEsperada, EsquemaSalarial.Compuesto), (base2!.Monto, base2.Esquema));
        Assert.Null(await Base(s, m, m.P2.NombramientoId, a2));
        Assert.Empty(await Avisos(s, m, p));
    }

    [Fact]
    public async Task traslado_aplicado_con_ascenso_en_o_antes_de_rige_se_revierte()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P2.Id];
        await AprobarTodas(m, [id]);
        var ascenso = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(-10));
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(ascenso));
        var nuevo = (long)(await Valor("SELECT nombramiento_resultante_id FROM solicitud_accion_personal WHERE id = @id", ("id", ascenso)))!;
        await TrasladoRevertido(s, m, id, nuevo);

        // Idempotente: otro movimiento despues no vuelve a revertir ni a escribir.
        var otro = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Traslado, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(40));
        await Json(await Aprobar(m, m.Jefa.UsuarioId, otro), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(otro));
        await TrasladoRevertido(s, m, id, nuevo);
    }

    [Fact]
    public async Task alta_directa_en_otra_categoria_el_dia_de_rige_revierte_el_traslado_aplicado()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P2.Id];
        await AprobarTodas(m, [id]);
        await s.Cerrar(m, m.P2.NombramientoId, SemillaAumentoEscala.A2);
        var (r, nuevo) = await Alta(s, m, m.P2.Id, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2);
        Assert.Equal(ResultadoNombramiento.Creado, r);
        await TrasladoRevertido(s, m, id, nuevo!.Id, SemillaAumentoEscala.BaseD2);
    }

    [Fact]
    public async Task reversion_con_conflicto_no_pisa_deja_constancia_y_el_aviso_sigue()
    {
        // Quien resolvio el Global (ultimo firmante, Rh) queda ligado a la persona: la BD rechaza anularlo (SAVEPOINT).
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P2.Id];
        await AprobarTodas(m, [id]);
        await s.Insumos.Escalar<long>("UPDATE usuario SET persona_id = @p WHERE id = @u RETURNING id", ("p", m.P2.Id), ("u", m.Rh.UsuarioId));
        var ascenso = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(-10));
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(ascenso));

        // El Global sigue (no se pisa); nada se restituye con un Global vigente; la fila queda anulada y hay constancia.
        Assert.Equal("Aprobado", await Valor("SELECT estado FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)));
        Assert.Equal(0L, await Cuenta("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p AND vigente_desde >= @a", ("p", m.P2.Id), ("a", SemillaAumentoEscala.A2)));
        Assert.Equal(0L, await Cuenta("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Compuesto' AND vigente_desde >= @a", ("p", m.P2.Id), ("a", SemillaAumentoEscala.A2)));
        Assert.NotNull(await Fila(id, "anulado_en"));
        var constancia = await Constancia(id, "accion_personal_salario_revertido");
        Assert.Contains("resolutor_es_la_persona", constancia);
        Assert.Contains("componente_choca_con_global", constancia);
        Assert.DoesNotContain("1050000", constancia);
        // El aviso de datos faltantes sigue saltando mientras ese Global rija.
        var aviso = Assert.Single(await Avisos(s, m, m.P2.Id));
        Assert.Equal(id.ToString(), aviso.Referencia);
        Assert.DoesNotContain("1050000", aviso.Mensaje);
    }

    // ----- Revision de b98ca35 (C-1 / I-2): cuando la reversion NO procede -----

    [Fact]
    public async Task movimiento_dentro_de_la_categoria_en_o_antes_de_rige_no_revierte()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        await AprobarTodas(m, [acc[m.P1.Id], acc[m.P2.Id], acc[m.P3.Id]]);
        foreach (var p in new[] { m.P1.Id, m.P2.Id, m.P3.Id }) Assert.NotNull(await Fila(acc[p], "aplicado_en"));
        // P2 (traslado) y P3 (Congelado): traslado por accion a otra plaza de la MISMA categoria, antes de rige.
        foreach (var p in new[] { m.P2.Id, m.P3.Id })
        {
            var t = await AccionMovimiento(m, p, ClaseMovimiento.Traslado, await s.Plaza(m, m.CategoriaC), SemillaAumentoEscala.A2.AddDays(-10));
            await Json(await Aprobar(m, m.Jefa.UsuarioId, t), HttpStatusCode.OK);
            Assert.Equal("Aprobada", await Estado(t));
        }
        // P1 (Aumento): alta directa en la misma categoria el dia de rige.
        await s.Cerrar(m, m.P1.NombramientoId, SemillaAumentoEscala.A2);
        Assert.Equal(ResultadoNombramiento.Creado, (await Alta(s, m, m.P1.Id, await s.Plaza(m, m.CategoriaC), SemillaAumentoEscala.A2)).Item1);

        foreach (var p in new[] { m.P1.Id, m.P2.Id, m.P3.Id })
        {
            Assert.Null(await Fila(acc[p], "anulado_en"));
            Assert.Null(await Constancia(acc[p], "accion_personal_salario_revertido"));
        }
        Assert.Equal("Aprobado", await Valor("SELECT estado FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)));
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)));
    }

    [Fact]
    public async Task plaza_reclasificada_en_sitio_no_revierte_ni_acota_y_deja_constancia_una_vez()
    {
        // Revision C-1: la categoria de la plaza se edito en sitio (reclasificacion / cambio de presupuesto); la persona no cambio
        // de categoria. Su siguiente movimiento no puede anular el aumento ganado.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        await AprobarTodas(m, [acc[m.P1.Id], acc[m.P2.Id]]);
        foreach (var p in new[] { m.P1, m.P2 })
            await Valor("UPDATE plaza SET categoria_salarial_id = @c WHERE id = @id RETURNING id", ("c", m.CategoriaD), ("id", p.PlazaId!.Value));
        var perfiles = await Cuenta("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id));
        var componentes = await Cuenta("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p", ("p", m.P2.Id));
        for (var i = 1; i <= 2; i++)
            foreach (var p in new[] { m.P1.Id, m.P2.Id })
            {
                var t = await AccionMovimiento(m, p, ClaseMovimiento.Traslado, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(30 * i));
                await Json(await Aprobar(m, m.Jefa.UsuarioId, t), HttpStatusCode.OK);
            }

        foreach (var p in new[] { m.P1.Id, m.P2.Id })
        {
            Assert.Null(await Fila(acc[p], "anulado_en"));
            Assert.Null(await Fila(acc[p], "restituido_desde"));
            Assert.Null(await Constancia(acc[p], "accion_personal_salario_revertido"));
            var constancia = await Constancia(acc[p], "accion_personal_salario_no_revertido");
            Assert.Equal(1, constancia!.Split('|').Length);
            Assert.Contains("categoria_de_plaza_cambiada", constancia);
        }
        Assert.Equal("Aprobado", await Valor("SELECT estado FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)));
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)));
        Assert.Equal(perfiles, await Cuenta("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id)));
        Assert.Equal(componentes, await Cuenta("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p", ("p", m.P2.Id)));
    }

    [Fact]
    public async Task congelado_aplicado_con_ascenso_en_o_antes_de_rige_se_anula_sin_tocar_perfiles_ni_pluses()
    {
        // Comportamiento fijado: una fila sin efecto en perfiles (Congelado; igual SinCambio) se anula con motivo y nada mas.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P3.Id];
        await AprobarTodas(m, [id]);
        Assert.Equal("Congelado", await Fila(id, "resultado"));
        Assert.NotNull(await Fila(id, "aplicado_en"));
        const string Perfiles = "SELECT string_agg(id || ':' || estado || ':' || coalesce(vigente_hasta::text, '-'), ',' ORDER BY id) FROM planilla.perfil_pago WHERE persona_id = @p";
        const string Pluses = "SELECT string_agg(id || ':' || estado || ':' || coalesce(vigente_hasta::text, '-'), ',' ORDER BY id) FROM planilla.componente_persona WHERE persona_id = @p";
        var antesPerfiles = await Valor(Perfiles, ("p", m.P3.Id));
        var antesPluses = await Valor(Pluses, ("p", m.P3.Id));
        var ascenso = await AccionMovimiento(m, m.P3.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);

        Assert.Equal("Aprobada", await Estado(id));
        Assert.NotNull(await Fila(id, "anulado_en"));
        Assert.Equal(AplicacionSalarioReconocido.MotivoReversion, await Fila(id, "motivo_anulacion"));
        Assert.Contains("Congelado", await Constancia(id, "accion_personal_salario_revertido"));
        Assert.Equal(antesPerfiles, await Valor(Perfiles, ("p", m.P3.Id)));
        Assert.Equal(antesPluses, await Valor(Pluses, ("p", m.P3.Id)));
    }

    [Fact]
    public async Task fila_de_otra_escala_en_la_categoria_nueva_no_se_toca()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P1.Id];
        await AprobarTodas(m, [id]);
        var ascenso = await AccionMovimiento(m, m.P1.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(-10));
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        Assert.NotNull(await Fila(id, "anulado_en"));
        var nuevo = (long)(await Valor("SELECT nombramiento_resultante_id FROM solicitud_accion_personal WHERE id = @id", ("id", ascenso)))!;

        // Una fila aplicada de una escala posterior en la categoria NUEVA (D), rige despues del ascenso.
        var otra = await s.Accion(m, m.P1.Id);
        var filaD = await s.Reconocido(m, new SemillaAumentoEscala.FilaReconocida(otra, m.P1.Id, nuevo, m.CategoriaD, m.Escala2,
            ResultadoAumento.Aumento, EsquemaSalarial.Compuesto, EsquemaSalarial.Compuesto, SemillaAumentoEscala.BaseD1, SemillaAumentoEscala.BaseD2,
            SemillaAumentoEscala.A2.AddDays(60)));
        await s.Aplicar(m, filaD);
        // Traslado dentro de D antes de su rige (en rige queda OTRO nombramiento); esa plaza se reclasifica despues en sitio. La
        // categoria en rige ya no se puede establecer: el movimiento siguiente no la anula.
        var plazaY = await s.Plaza(m, m.CategoriaD);
        await Mover(m, m.P1.Id, plazaY, SemillaAumentoEscala.A2.AddDays(50));
        Assert.Null(await Valor("SELECT anulado_en FROM planilla.salario_reconocido WHERE id = @id", ("id", filaD)));
        await CambiarCategoriaPlaza(s, m, plazaY, m.CategoriaC);
        await Mover(m, m.P1.Id, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(90));

        Assert.Null(await Valor("SELECT anulado_en FROM planilla.salario_reconocido WHERE id = @id", ("id", filaD)));
        Assert.Null(await Constancia(otra, "accion_personal_salario_revertido"));
        Assert.Contains("\"codigo\":\"categoria_de_plaza_cambiada\"", await Constancia(otra, "accion_personal_salario_no_revertido"));
        Assert.Equal(1, (await Constancia(id, "accion_personal_salario_revertido"))!.Split('|').Length);
    }

    // ----- Re-revision N-1: la categoria en rige (o la del sucesor) no se puede establecer => ni se anula ni se acota -----

    /// <summary>Traslado de la persona a la plaza dada, por accion de personal aprobada (con barrido).</summary>
    private async Task Mover(SemillaAumentoEscala.Mundo m, long persona, long plaza, DateOnly fecha)
    {
        var t = await AccionMovimiento(m, persona, ClaseMovimiento.Traslado, plaza, fecha);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, t), HttpStatusCode.OK);
        Assert.Equal("Aprobada", await Estado(t));
    }

    /// <summary>Cambia en sitio la categoria de la plaza por la ruta real (deja su movimiento_plaza).</summary>
    private static async Task CambiarCategoriaPlaza(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m, long plaza, long categoria,
        bool reclasificar = false) =>
        Assert.Equal(ResultadoPlaza.Ok, await s.EnAlcance<IPlazaRepositorio, ResultadoPlaza>(m.Inst, r => reclasificar
            // La reclasificacion exige vacante a su fecha: se registra hoy con fecha anterior a la ocupacion.
            ? r.ReclasificarAsync(m.Inst, m.Admin, plaza, "Profesional", "Completa", Condicion.Propiedad, "Estudio", SemillaAumentoEscala.Ingreso,
                new ClasificacionPlaza(null, null, categoria, null, null, null, null, null))
            : r.CambiarPresupuestoAsync(m.Inst, m.Admin, plaza, null, null, null, "Presupuesto", SemillaAumentoEscala.A2,
                new ClasificacionPlaza(null, null, categoria, null, null, null, null, null))));

    /// <summary>La fila sigue aplicada, sin anular ni acotar, y solo hay una constancia, con el codigo dado y sin montos.</summary>
    private async Task SinTocar(long accion, string bitacora, string codigo)
    {
        Assert.NotNull(await Fila(accion, "aplicado_en"));
        Assert.Null(await Fila(accion, "anulado_en"));
        Assert.Null(await Fila(accion, "restituido_desde"));
        Assert.Null(await Constancia(accion, "accion_personal_salario_revertido"));
        Assert.Null(await Constancia(accion));
        var constancia = await Constancia(accion, bitacora);
        Assert.NotNull(constancia);
        Assert.Single(constancia.Split('|'));
        Assert.Contains("\"codigo\":\"" + codigo + "\"", constancia);
        Assert.DoesNotContain("monto", constancia, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("1050000", constancia);
        Assert.DoesNotContain("200000", constancia);
    }

    /// <summary>El Global del traslado de P2 sigue abierto y aprobado, sin continuaciones.</summary>
    private async Task GlobalIntacto(SemillaAumentoEscala.Mundo m)
    {
        Assert.Equal(1L, await Cuenta("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global' AND estado = 'Aprobado' AND vigente_hasta IS NULL",
            ("p", m.P2.Id)));
        Assert.Equal(2L, await Cuenta("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id)));
        Assert.Equal(0L, await Cuenta("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p AND vigente_desde >= @a",
            ("p", m.P2.Id), ("a", SemillaAumentoEscala.A2)));
    }

    [Fact]
    public async Task reversion_no_procede_si_la_plaza_en_rige_no_tiene_categoria()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        await AprobarTodas(m, [acc[m.P1.Id], acc[m.P2.Id]]);
        foreach (var p in new[] { m.P1.Id, m.P2.Id })
        {
            await Mover(m, p, await s.Plaza(m, null), SemillaAumentoEscala.A2.AddDays(-10));
            await SinTocar(acc[p], "accion_personal_salario_no_revertido", "categoria_no_determinada");
            // Idempotente: otro movimiento no repite la constancia.
            await Mover(m, p, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(40));
            await SinTocar(acc[p], "accion_personal_salario_no_revertido", "categoria_no_determinada");
        }
        await GlobalIntacto(m);
        Assert.Equal(acc[m.P2.Id].ToString(), Assert.Single(await Avisos(s, m, m.P2.Id)).Referencia);
    }

    [Fact]
    public async Task reversion_no_procede_si_la_plaza_en_rige_cambio_despues_del_nombramiento()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        await AprobarTodas(m, [acc[m.P1.Id], acc[m.P2.Id]]);
        foreach (var (p, reclasificar) in new[] { (m.P1.Id, true), (m.P2.Id, false) })
        {
            // Aplicada con N1; traslado retroactivo DENTRO de la categoria (N2, plaza Y) y luego Y cambia en sitio.
            var plazaY = await s.Plaza(m, m.CategoriaC);
            await Mover(m, p, plazaY, SemillaAumentoEscala.A2.AddDays(-10));
            await CambiarCategoriaPlaza(s, m, plazaY, m.CategoriaD, reclasificar);
            foreach (var dias in new[] { 30, 60 })
            {
                await Mover(m, p, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(dias));
                await SinTocar(acc[p], "accion_personal_salario_no_revertido", "categoria_de_plaza_cambiada");
            }
        }
        await GlobalIntacto(m);
        Assert.Equal(acc[m.P2.Id].ToString(), Assert.Single(await Avisos(s, m, m.P2.Id)).Referencia);
    }

    [Fact]
    public async Task cambio_de_la_plaza_anterior_al_nombramiento_no_impide_la_reversion()
    {
        // Control: la plaza se reclasifico ANTES de nombrar a la persona; su categoria si es la del nombramiento.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P2.Id];
        await AprobarTodas(m, [id]);
        var plaza = await s.Plaza(m, m.CategoriaC);
        await CambiarCategoriaPlaza(s, m, plaza, m.CategoriaD);
        await Mover(m, m.P2.Id, plaza, SemillaAumentoEscala.A2.AddDays(-10));
        var nuevo = (long)(await Valor("SELECT max(id) FROM nombramiento WHERE persona_id = @p", ("p", m.P2.Id)))!;
        await TrasladoRevertido(s, m, id, nuevo);
    }

    [Fact]
    public async Task acote_no_procede_si_la_plaza_sucesora_no_tiene_categoria_en_los_dos_ordenes()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var fin = SemillaAumentoEscala.A2.AddDays(30);
        foreach (var movimientoPrimero in new[] { false, true })
        {
            var m = await s.Crear();
            var id = (await GenerarYEnviar(s, m))[m.P2.Id];
            if (!movimientoPrimero) await AprobarTodas(m, [id]);
            await Mover(m, m.P2.Id, await s.Plaza(m, null), fin);
            if (movimientoPrimero) await AprobarTodas(m, [id]);
            await SinTocar(id, "accion_personal_traslado_no_acotado", "categoria_sucesora_no_determinada");
            await Mover(m, m.P2.Id, await s.Plaza(m, m.CategoriaD), fin.AddDays(30));
            await SinTocar(id, "accion_personal_traslado_no_acotado", "categoria_sucesora_no_determinada");
            await GlobalIntacto(m);
        }
    }

    [Fact]
    public async Task acote_no_procede_si_la_plaza_sucesora_cambio_despues_del_nombramiento_en_los_dos_ordenes()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var fin = SemillaAumentoEscala.A2.AddDays(30);
        foreach (var movimientoPrimero in new[] { false, true })
        {
            var m = await s.Crear();
            var id = (await GenerarYEnviar(s, m))[m.P2.Id];
            if (!movimientoPrimero) await AprobarTodas(m, [id]);
            // Traslado dentro de la categoria a la plaza Y, que despues cambia en sitio.
            var plazaY = await s.Plaza(m, m.CategoriaC);
            await Mover(m, m.P2.Id, plazaY, fin);
            await CambiarCategoriaPlaza(s, m, plazaY, m.CategoriaD);
            if (movimientoPrimero) await AprobarTodas(m, [id]);
            foreach (var dias in new[] { 30, 60 })
            {
                await Mover(m, m.P2.Id, await s.Plaza(m, m.CategoriaD), fin.AddDays(dias));
                await SinTocar(id, "accion_personal_traslado_no_acotado", "categoria_de_plaza_sucesora_cambiada");
            }
            await GlobalIntacto(m);
        }
    }

    [Fact]
    public async Task acote_no_procede_si_la_plaza_en_rige_cambio_a_la_categoria_de_la_fila()
    {
        // En rige queda otro nombramiento cuya plaza hoy dice la categoria de la fila solo porque se edito en sitio (era D).
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P2.Id];
        await AprobarTodas(m, [id]);
        var plazaY = await s.Plaza(m, m.CategoriaD);
        await s.Trasladar(m, m.P2.Id, m.P2.NombramientoId, plazaY, SemillaAumentoEscala.A2.AddDays(-10));
        await CambiarCategoriaPlaza(s, m, plazaY, m.CategoriaC);
        foreach (var dias in new[] { 30, 60 })
        {
            await Mover(m, m.P2.Id, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(dias));
            await SinTocar(id, "accion_personal_traslado_no_acotado", "categoria_de_plaza_cambiada");
        }
        await GlobalIntacto(m);
    }

    [Fact]
    public async Task presupuesto_de_la_plaza_con_que_se_aplico_no_impide_el_acote()
    {
        // La aplicacion ya comprobo la categoria de ese nombramiento: un cambio de presupuesto sin cambio de categoria no lo pone en duda.
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P2.Id];
        await AprobarTodas(m, [id]);
        await CambiarCategoriaPlaza(s, m, m.P2.PlazaId!.Value, m.CategoriaC);
        var fin = SemillaAumentoEscala.A2.AddDays(30);
        await Mover(m, m.P2.Id, await s.Plaza(m, m.CategoriaD), fin);
        var nuevo = (long)(await Valor("SELECT max(id) FROM nombramiento WHERE persona_id = @p", ("p", m.P2.Id)))!;
        await TrasladoAcotado(s, m, id, 0, fin, nuevoNombramiento: nuevo);
    }

    [Fact]
    public async Task sin_cambio_aplicado_con_ascenso_en_o_antes_de_rige_se_anula_sin_tocar_perfiles_ni_pluses()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var accion = await s.Accion(m, m.P1.Id, ClaseMovimiento.ActualizacionInformacion, estado: EstadoSolicitudAccion.Aprobada);
        var fila = await s.Reconocido(m, new SemillaAumentoEscala.FilaReconocida(accion, m.P1.Id, m.P1.NombramientoId, m.CategoriaC, m.Escala2,
            ResultadoAumento.SinCambio, EsquemaSalarial.Compuesto, EsquemaSalarial.Compuesto, SemillaAumentoEscala.BaseC1, SemillaAumentoEscala.BaseC1,
            SemillaAumentoEscala.A2));
        await s.Aplicar(m, fila);
        const string Huella = @"SELECT (SELECT string_agg(id || ':' || estado || ':' || coalesce(vigente_hasta::text, '-'), ',' ORDER BY id) FROM planilla.perfil_pago WHERE persona_id = @p)
            || '/' || (SELECT string_agg(id || ':' || estado || ':' || coalesce(vigente_hasta::text, '-'), ',' ORDER BY id) FROM planilla.componente_persona WHERE persona_id = @p)";
        var antes = await Valor(Huella, ("p", m.P1.Id));
        Assert.NotNull(antes);
        await Mover(m, m.P1.Id, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2);

        Assert.Equal("Aprobada", await Estado(accion));
        Assert.NotNull(await Fila(accion, "anulado_en"));
        Assert.Equal(AplicacionSalarioReconocido.MotivoReversion, await Fila(accion, "motivo_anulacion"));
        Assert.Contains("\"resultado\":\"SinCambio\"", await Constancia(accion, "accion_personal_salario_revertido"));
        Assert.Equal(antes, await Valor(Huella, ("p", m.P1.Id)));
    }

    [Fact]
    public async Task reversion_con_global_cerrado_a_mano_no_pisa_y_el_aviso_sigue()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P2.Id];
        await AprobarTodas(m, [id]);
        var cierre = SemillaAumentoEscala.A2.AddDays(30);
        await Valor("UPDATE planilla.perfil_pago SET vigente_hasta = @h WHERE persona_id = @p AND esquema = 'Global' RETURNING id", ("h", cierre), ("p", m.P2.Id));
        var ascenso = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(-10));
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);

        Assert.Equal("Aprobado", await Valor("SELECT estado FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)));
        Assert.Equal(cierre, await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m.P2.Id)));
        Assert.Equal(0L, await Cuenta("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p AND vigente_desde >= @a", ("p", m.P2.Id), ("a", SemillaAumentoEscala.A2)));
        Assert.Equal(0L, await Cuenta("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Compuesto' AND vigente_desde >= @a", ("p", m.P2.Id), ("a", SemillaAumentoEscala.A2)));
        Assert.NotNull(await Fila(id, "anulado_en"));
        var constancia = await Constancia(id, "accion_personal_salario_revertido");
        Assert.Contains("perfil_global_modificado", constancia);
        Assert.Contains("componente_choca_con_global", constancia);
        Assert.Equal(id.ToString(), Assert.Single(await Avisos(s, m, m.P2.Id)).Referencia);
    }

    [Fact]
    public async Task el_barrido_no_cruza_instituciones()
    {
        // Mundo B: traslado aplicado y cambio de categoria <= rige entrado sin barrido (dato directo). Desde el alcance de A, el
        // servicio llamado con la institucion o la persona de B no toca nada; desde B, la repara.
        await using var s = new SemillaAumentoEscala(pg);
        var a = await s.Crear(codigo: "SWA" + Guid.NewGuid().ToString("N")[..6]);
        var b = await s.Crear(codigo: "SWB" + Guid.NewGuid().ToString("N")[..6]);
        var idB = (await GenerarYEnviar(s, b))[b.P2.Id];
        await AprobarTodas(b, [idB]);
        await s.Trasladar(b, b.P2.Id, b.P2.NombramientoId, await s.Plaza(b, b.CategoriaD), SemillaAumentoEscala.A2.AddDays(-10));

        async Task Barrer(SemillaAumentoEscala.Mundo alcance, long inst, long persona) =>
            await s.EnAlcance<IServiceProvider, bool>(alcance.Inst, async sp =>
            {
                var general = sp.GetRequiredService<Gente360DbContext>();
                await using var tx = await general.Database.BeginTransactionAsync();
                await sp.GetRequiredService<IAplicacionSalarioReconocido>().AcotarPorCambioCategoriaAsync(general, inst, persona,
                    SemillaAumentoEscala.A2.AddDays(-10), null, CancellationToken.None);
                await general.SaveChangesAsync();
                await tx.CommitAsync();
                return true;
            });

        await Barrer(a, b.Inst, b.P2.Id);
        await Barrer(a, a.Inst, b.P2.Id);
        Assert.Null(await Fila(idB, "anulado_en"));
        Assert.Equal("Aprobado", await Valor("SELECT estado FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", b.P2.Id)));
        Assert.Null(await Constancia(idB, "accion_personal_salario_revertido"));

        await Barrer(b, b.Inst, b.P2.Id);
        Assert.NotNull(await Fila(idB, "anulado_en"));
        Assert.Equal("Anulado", await Valor("SELECT estado FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", b.P2.Id)));
    }

    [Fact]
    public async Task aumento_simple_aplicado_con_ascenso_en_o_antes_de_rige_queda_anulado()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var id = (await GenerarYEnviar(s, m))[m.P1.Id];
        await AprobarTodas(m, [id]);
        var ascenso = await AccionMovimiento(m, m.P1.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);
        var nuevo = (long)(await Valor("SELECT nombramiento_resultante_id FROM solicitud_accion_personal WHERE id = @id", ("id", ascenso)))!;

        Assert.Equal("Aprobada", await Estado(id));
        Assert.NotNull(await Fila(id, "anulado_en"));
        Assert.Equal(AplicacionSalarioReconocido.MotivoReversion, await Fila(id, "motivo_anulacion"));
        Assert.Contains("\"resultado\":\"Aumento\"", await Constancia(id, "accion_personal_salario_revertido"));
        Assert.Equal(SemillaAumentoEscala.BaseD2, (await Base(s, m, nuevo, SemillaAumentoEscala.A2))!.Monto);
        Assert.Null(await Base(s, m, m.P1.NombramientoId, SemillaAumentoEscala.A2));
        // Revision I-1: el detalle de la accion y la pestana de la escala la muestran revertida, con su motivo.
        var detalle = await Json(await m.D.Cliente(m.Calc, m.Inst).GetAsync($"/acciones-personal/{id}"), HttpStatusCode.OK);
        var salario = detalle.GetProperty("salario");
        Assert.NotEqual(JsonValueKind.Null, salario.GetProperty("aplicadoEn").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, salario.GetProperty("anuladoEn").ValueKind);
        Assert.Equal(AplicacionSalarioReconocido.MotivoReversion, salario.GetProperty("motivoAnulacion").GetString());
        var escala = await Json(await m.Entorno.CVer.GetAsync($"/planillas/escalas/{m.Escala2}/acciones"), HttpStatusCode.OK);
        var fila = escala.GetProperty("acciones").EnumerateArray().Single(x => x.GetProperty("accionId").GetInt64() == id);
        Assert.Equal(AplicacionSalarioReconocido.MotivoReversion, fila.GetProperty("motivoAnulacion").GetString());
        Assert.Equal("Aprobada", fila.GetProperty("estadoAccion").GetString());
    }

    [Fact]
    public async Task traslado_a_global_sin_cambio_de_categoria_sigue_abierto()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var cambio = SemillaAumentoEscala.A2.AddDays(30);
        // Control: el mismo traslado con un movimiento posterior DENTRO de la categoria se aplica igual que siempre.
        var m2 = await s.Crear();
        var acc2 = await GenerarYEnviar(s, m2);
        var id2 = acc2[m2.P2.Id];
        var dentro = await AccionMovimiento(m2, m2.P2.Id, ClaseMovimiento.Traslado, await s.Plaza(m2, m2.CategoriaC), cambio);
        await Json(await Aprobar(m2, m2.Jefa.UsuarioId, dentro), HttpStatusCode.OK);
        await AprobarTodas(m2, [id2]);
        Assert.Equal("Aprobada", await Estado(id2));
        Assert.NotNull(await Fila(id2, "aplicado_en"));
        Assert.Equal(1L, await Valor("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m2.P2.Id)));
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global'", ("p", m2.P2.Id)));
        Assert.Null(await Fila(id2, "restituido_desde"));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p AND vigente_desde > @d", ("p", m2.P2.Id), ("d", SemillaAumentoEscala.A2)));
    }

    [Fact]
    public async Task ascenso_anterior_a_rige_cancela_la_accion_pendiente_como_antes()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var escalaP1 = acc[m.P1.Id];

        var ascenso = await AccionMovimiento(m, m.P1.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2.AddDays(-10));
        await Json(await Aprobar(m, m.Jefa.UsuarioId, ascenso), HttpStatusCode.OK);

        Assert.Equal("Cancelada", await Estado(escalaP1));
        Assert.NotNull(await Fila(escalaP1, "anulado_en"));
        Assert.Null(await Fila(escalaP1, "aplicado_en"));
    }

    [Fact]
    public async Task lote_mixto_aprueba_las_elegibles_y_reporta_las_demas()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var ascenso = await AccionMovimiento(m, m.P3.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2);
        var otra = await s.Crear();
        var ajena = (await GenerarYEnviar(s, otra, enviar: false))[otra.P1.Id];
        var ids = new[] { acc[m.P1.Id], acc[m.P2.Id], ascenso, ajena };

        var sin = await Lote(m, m.Jefa.UsuarioId, ids, stepUp: false);
        Assert.Equal(HttpStatusCode.BadRequest, sin.StatusCode);
        Assert.Contains("step_up_requerido", await sin.Content.ReadAsStringAsync());
        Assert.Equal(1L, await Valor("SELECT nivel_actual FROM solicitud_accion_personal WHERE id = @id", ("id", acc[m.P1.Id])) is int n ? n : -1);

        var r = PorId(await Json(await Lote(m, m.Jefa.UsuarioId, ids), HttpStatusCode.OK));
        Assert.Equal("aprobada", r[acc[m.P1.Id]].GetProperty("codigo").GetString());
        Assert.Equal("EnAprobacion", r[acc[m.P1.Id]].GetProperty("estado").GetString());
        Assert.Equal("aprobada", r[acc[m.P2.Id]].GetProperty("codigo").GetString());
        Assert.Equal("clase_no_admitida", r[ascenso].GetProperty("codigo").GetString());
        Assert.Equal("no_encontrada", r[ajena].GetProperty("codigo").GetString());
        Assert.Equal(2, await Valor("SELECT nivel_actual FROM solicitud_accion_personal WHERE id = @id", ("id", acc[m.P1.Id])));
        Assert.Equal("EnAprobacion", await Estado(ascenso));
        Assert.Equal("PendienteEnviar", await Estado(ajena));
        // La bitacora del step-up del lote lleva la lista completa de ids.
        await using (var db = m.D.Admin())
        {
            var su = await db.Bitacora.AsNoTracking()
                .Where(x => x.InstitucionId == m.Inst && x.Accion == "stepup_confirmado" && x.Entidad == "accion_personal_lote").SingleAsync();
            var listados = JsonDocument.Parse(su.ValorAnterior!).RootElement.GetProperty("ids").EnumerateArray().Select(x => x.GetInt64()).ToList();
            Assert.Equal(ids.Order(), listados);
        }

        // Segundo nivel por lote (Rh): aplica.
        var r2 = PorId(await Json(await Lote(m, m.Rh.UsuarioId, [acc[m.P1.Id], acc[m.P2.Id]]), HttpStatusCode.OK));
        Assert.Equal("Aprobada", r2[acc[m.P1.Id]].GetProperty("estado").GetString());
        Assert.Equal("Aprobada", r2[acc[m.P2.Id]].GetProperty("estado").GetString());
    }

    [Fact]
    public async Task lote_no_admite_al_que_no_es_aprobador_del_nivel()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var r = PorId(await Json(await Lote(m, m.Rh.UsuarioId, [acc[m.P1.Id]]), HttpStatusCode.OK));
        Assert.Equal("no_es_aprobador", r[acc[m.P1.Id]].GetProperty("codigo").GetString());
        var a = PorId(await Json(await Lote(m, m.Admin, [acc[m.P1.Id]]), HttpStatusCode.OK));
        Assert.Equal("no_es_aprobador", a[acc[m.P1.Id]].GetProperty("codigo").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Lote(m, m.Jefa.UsuarioId, [acc[m.P1.Id], acc[m.P1.Id]])).StatusCode);
        Assert.Equal("EnAprobacion", await Estado(acc[m.P1.Id]));
    }

    [Fact]
    public async Task bitacora_de_aplicacion_sin_montos()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        await AprobarTodas(m, acc.Values);

        await using var db = m.D.Admin();
        var filas = await db.Bitacora.AsNoTracking()
            .Where(x => x.InstitucionId == m.Inst && x.Accion == "accion_personal_salario_aplicado").ToListAsync();
        Assert.Equal(4, filas.Count);
        Assert.All(filas, f =>
        {
            Assert.DoesNotContain("1050000", f.ValorNuevo);
            Assert.DoesNotContain("840000", f.ValorNuevo);
            Assert.DoesNotContain("1050000", f.ValorAnterior ?? "");
            Assert.DoesNotContain("840000", f.ValorAnterior ?? "");
            var j = JsonDocument.Parse(f.ValorNuevo!).RootElement;
            Assert.True(j.GetProperty("salarioReconocidoId").GetInt64() > 0);
            Assert.Equal(m.Escala2, j.GetProperty("escalaId").GetInt64());
        });
        var traslado = JsonDocument.Parse(filas.Single(f => f.EntidadId == acc[m.P2.Id].ToString()).ValorNuevo!).RootElement;
        Assert.Equal("AumentoConTraslado", traslado.GetProperty("resultado").GetString());
        Assert.True(traslado.GetProperty("perfilId").GetInt64() > 0);
    }

    [Fact]
    public async Task otra_institucion_no_aplica_ni_ve()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var a = await s.Crear();
        var accA = await GenerarYEnviar(s, a);
        var b = await s.Crear();
        var id = accA[a.P1.Id];

        Assert.Equal(HttpStatusCode.NotFound, (await b.D.Cliente(b.Jefa.UsuarioId, b.Inst).PostAprobarAsync($"/acciones-personal/{id}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.D.Cliente(b.Admin, b.Inst).PostAsync($"/acciones-personal/{id}/aplicar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.D.Cliente(b.Admin, b.Inst).GetAsync($"/acciones-personal/{id}")).StatusCode);
        var r = PorId(await Json(await Lote(b, b.Jefa.UsuarioId, [id]), HttpStatusCode.OK));
        Assert.Equal("no_encontrada", r[id].GetProperty("codigo").GetString());
        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Equal(1, await Valor("SELECT nivel_actual FROM solicitud_accion_personal WHERE id = @id", ("id", id)));
        Assert.Null(await Fila(id, "aplicado_en"));
    }

    // ----- Hallazgos de la revision de T8 -----

    [Fact]
    public async Task la_destinataria_no_aprueba_su_propia_accion_aunque_sea_admin()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];
        var admin = await m.D.Usuario(m.Inst, $"admin-p1@{m.Codigo}.test", admin: true);
        await Valor("UPDATE usuario SET persona_id = @p WHERE id = @u", ("p", m.P1.Id), ("u", admin));

        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(m, admin, id)).StatusCode);
        // Aunque la destinataria estuviera en el nivel actual de la cadena, tampoco aprueba.
        await Valor("UPDATE aprobacion_accion SET aprobador_persona_id = @p WHERE solicitud_id = @s AND orden = 1", ("p", m.P1.Id), ("s", id));
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(m, admin, id)).StatusCode);
        var lote = PorId(await Json(await Lote(m, admin, [id]), HttpStatusCode.OK));
        Assert.Equal("misma_persona", lote[id].GetProperty("codigo").GetString());
        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Equal(1, await Valor("SELECT nivel_actual FROM solicitud_accion_personal WHERE id = @id", ("id", id)));
        Assert.Null(await Fila(id, "aplicado_en"));
    }

    [Fact]
    public async Task admin_fuera_de_la_cadena_no_aprueba_una_accion_de_escala()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];
        Assert.Equal(HttpStatusCode.NotFound, (await Aprobar(m, m.Admin, id)).StatusCode);
        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Equal(1, await Valor("SELECT nivel_actual FROM solicitud_accion_personal WHERE id = @id", ("id", id)));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM aprobacion_accion WHERE solicitud_id = @id AND estado <> 'Pendiente'", ("id", id)));
    }

    [Fact]
    public async Task cancelar_con_estado_esperado_no_cancela_si_cambio()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m, enviar: false);
        var enviada = acc[m.P1.Id];
        var pendiente = acc[m.P2.Id];
        await Json(await m.D.Cliente(m.Calc, m.Inst).PostAsJsonAsync("/acciones-personal/enviar", new { ids = new[] { enviada } }), HttpStatusCode.OK);

        var r = await s.EnAlcance<ISolicitudAccionPersonalRepositorio, ResultadoResolucionAccion>(m.Inst,
            repo => repo.CancelarAsync(m.Inst, enviada, m.Calc, CancellationToken.None, estadoEsperado: EstadoSolicitudAccion.PendienteEnviar));
        Assert.Equal(ResultadoResolucionAccion.EstadoInvalido, r);
        Assert.Equal("EnAprobacion", await Estado(enviada));
        Assert.Null(await Fila(enviada, "anulado_en"));

        var r2 = await s.EnAlcance<ISolicitudAccionPersonalRepositorio, ResultadoResolucionAccion>(m.Inst,
            repo => repo.CancelarAsync(m.Inst, pendiente, m.Calc, CancellationToken.None, estadoEsperado: EstadoSolicitudAccion.PendienteEnviar));
        Assert.Equal(ResultadoResolucionAccion.Resuelta, r2);
        Assert.Equal("Cancelada", await Estado(pendiente));
        Assert.NotNull(await Fila(pendiente, "anulado_en"));
    }

    // ----- Fix round 1 (revision de T9) -----

    private static HttpClient Con(WebApplicationFactory<Program> f, long usuario, long inst)
    {
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    /// <summary>
    /// Espera (consultando pg_stat_activity, sin dormir a ciegas) a que haya n sesiones bloqueadas, directa o transitivamente
    /// (en cola detras de otra), por la conexion <paramref name="bloqueador"/>. Solo cuenta las de esta prueba, no las de otras clases.
    /// </summary>
    private async Task EsperarBloqueadas(int bloqueador, int n)
    {
        var limite = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            var esperando = (long)(await Valor(@"WITH RECURSIVE b(pid) AS (
                    SELECT a.pid FROM pg_stat_activity a WHERE pg_blocking_pids(a.pid) @> ARRAY[@b]
                    UNION
                    SELECT a.pid FROM pg_stat_activity a JOIN b ON pg_blocking_pids(a.pid) @> ARRAY[b.pid])
                SELECT count(*) FROM b", ("b", bloqueador)))!;
            if (esperando >= n) return;
            Assert.True(DateTime.UtcNow < limite, $"Solo {esperando} de {n} peticiones llegaron a esperar el candado.");
            await Task.Delay(50);
        }
    }

    /// <summary>Plus incompatible aprobado desde A2 para P2 (no se puede cerrar en A2): la aplicacion del traslado choca.</summary>
    private static async Task<long> PlusIncompatibleDesdeA2(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m)
    {
        var (plus, _) = await s.Insumos.Plus(m.Entorno, conVersion: true, permiteGlobal: false);
        return await s.Insumos.Escalar<long>(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, monto, respaldo,
                vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
            VALUES (@i, @p, @pl, 1, 5000, 'Acuerdo', @d, 'Aprobado', @u, now(), @r, now()) RETURNING id",
            ("i", m.Inst), ("p", m.P2.Id), ("pl", plus), ("d", SemillaAumentoEscala.A2), ("u", m.Calc), ("r", m.Rev));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task rechazo_concurrente_con_la_ultima_aprobacion_no_deja_fila_aplicada_con_accion_rechazada(bool apruebaPrimero)
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];
        await Json(await Aprobar(m, m.Jefa.UsuarioId, id), HttpStatusCode.OK);

        // Pool amplio: con el del fixture (MaxPoolSize=1) las dos peticiones se serializarian en el pool y nunca competirian.
        await using var f = new FabricaApi(new NpgsqlConnectionStringBuilder(pg.CadenaApp) { MaxPoolSize = 30 }.ConnectionString);
        var rh = Con(f, m.Rh.UsuarioId, m.Inst);
        Task<HttpResponseMessage> Aprobacion() => rh.PostAprobarAsync($"/acciones-personal/{id}/aprobar");
        Task<HttpResponseMessage> Rechazo() => rh.PostAsJsonAsync($"/acciones-personal/{id}/rechazar", new { motivo = "No procede" });

        // Las dos peticiones ya leyeron EnAprobacion (sus validaciones pasan) y esperan el candado de la fila de la accion, en orden.
        HttpResponseMessage primera, segunda;
        await using (var bloqueo = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await bloqueo.OpenAsync();
            var pidBloqueo = bloqueo.ProcessID;
            await using var tx = await bloqueo.BeginTransactionAsync();
            await using (var cmd = new NpgsqlCommand("SELECT 1 FROM solicitud_accion_personal WHERE id = @id FOR UPDATE", bloqueo, tx))
            {
                cmd.Parameters.AddWithValue("id", id);
                await cmd.ExecuteScalarAsync();
            }
            var t1 = apruebaPrimero ? Aprobacion() : Rechazo();
            await EsperarBloqueadas(pidBloqueo, 1);
            var t2 = apruebaPrimero ? Rechazo() : Aprobacion();
            await EsperarBloqueadas(pidBloqueo, 2);
            await tx.CommitAsync();
            primera = await t1;
            segunda = await t2;
        }

        // Gana la primera; la segunda encuentra la accion ya resuelta (409) y no la pisa.
        Assert.Equal(HttpStatusCode.OK, primera.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
        var estado = await Estado(id);
        var aplicada = await Fila(id, "aplicado_en") is not null;
        var anulada = await Fila(id, "anulado_en") is not null;
        Assert.Equal(apruebaPrimero ? "Aprobada" : "Rechazada", estado);
        Assert.Equal(estado == "Aprobada", aplicada);
        if (estado is "Rechazada" or "Cancelada") Assert.True(anulada && !aplicada);
    }

    [Fact]
    public async Task pendiente_de_aplicar_sin_salida_se_cancela_y_libera_a_la_persona()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P2.Id];
        await PlusIncompatibleDesdeA2(s, m);
        await Json(await Aprobar(m, m.Jefa.UsuarioId, id), HttpStatusCode.OK);
        await Json(await Aprobar(m, m.Rh.UsuarioId, id), HttpStatusCode.OK);
        Assert.Equal("FirmadaPendienteAplicar", await Estado(id));

        // Sin planilla.calcular: el admin (403, sin bypass) y Ver (404). Sin motivo: 400.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await m.D.Cliente(m.Admin, m.Inst).PostAsJsonAsync($"/acciones-personal/{id}/cancelar", new { motivo = "Sin salida" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await m.Entorno.CVer.PostAsJsonAsync($"/acciones-personal/{id}/cancelar", new { motivo = "Sin salida" })).StatusCode);
        var calc = m.D.Cliente(m.Calc, m.Inst);
        Assert.Equal(HttpStatusCode.BadRequest, (await calc.PostAsync($"/acciones-personal/{id}/cancelar", null)).StatusCode);
        Assert.Equal("FirmadaPendienteAplicar", await Estado(id));
        Assert.Null(await Fila(id, "anulado_en"));

        Assert.Equal(HttpStatusCode.NoContent,
            (await calc.PostAsJsonAsync($"/acciones-personal/{id}/cancelar", new { motivo = "El plus no se puede cerrar en la fecha" })).StatusCode);
        Assert.Equal("Cancelada", await Estado(id));
        Assert.NotNull(await Fila(id, "anulado_en"));
        Assert.Null(await Fila(id, "aplicado_en"));

        var r = await s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(m.Inst,
            g => g.GenerarAsync(m.Inst, m.Escala2, m.EscalaCreadaPor, CancellationToken.None));
        Assert.Equal(1, r.Generadas);
        Assert.Equal(2L, await Valor("SELECT count(*) FROM solicitud_accion_personal WHERE persona_id = @p AND escala_numero = 2", ("p", m.P2.Id)));
    }

    [Fact]
    public async Task una_accion_no_salarial_pendiente_de_aplicar_no_se_cancela()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var mov = await AccionMovimiento(m, m.P1.Id, ClaseMovimiento.Traslado, await s.Plaza(m, m.CategoriaC), SemillaAumentoEscala.A2);
        await Valor("UPDATE solicitud_accion_personal SET estado = 'FirmadaPendienteAplicar' WHERE id = @id", ("id", mov));
        Assert.Equal(HttpStatusCode.Conflict,
            (await m.D.Cliente(m.Admin, m.Inst).PostAsJsonAsync($"/acciones-personal/{mov}/cancelar", new { motivo = "x" })).StatusCode);
        Assert.Equal("FirmadaPendienteAplicar", await Estado(mov));
    }

    /// <summary>Doble de la aplicacion: lanza una excepcion no clasificada para las acciones indicadas; el resto delega en la real.</summary>
    private sealed class AplicacionQueFalla(IAplicacionSalarioReconocido real, HashSet<long> fallan) : IAplicacionSalarioReconocido
    {
        public Task<ResultadoResolucionAccion> AplicarAsync(Gente360.Infraestructura.Persistencia.Gente360DbContext general, long inst,
            SolicitudAccionPersonal sol, long? usuarioId, CancellationToken ct) =>
            fallan.Contains(sol.Id) ? throw new InvalidOperationException("falla de prueba") : real.AplicarAsync(general, inst, sol, usuarioId, ct);

        public Task AnularAsync(Gente360.Infraestructura.Persistencia.Gente360DbContext general, long inst, long accionId, CancellationToken ct) =>
            real.AnularAsync(general, inst, accionId, ct);

        public Task CancelarPorCambioCategoriaAsync(Gente360.Infraestructura.Persistencia.Gente360DbContext general, long inst, long personaId,
            long? categoriaNueva, DateOnly fechaCambio, long? usuarioId, CancellationToken ct) =>
            real.CancelarPorCambioCategoriaAsync(general, inst, personaId, categoriaNueva, fechaCambio, usuarioId, ct);

        public Task AcotarPorCambioCategoriaAsync(Gente360.Infraestructura.Persistencia.Gente360DbContext general, long inst, long personaId,
            DateOnly fechaCambio, long? usuarioId, CancellationToken ct) =>
            real.AcotarPorCambioCategoriaAsync(general, inst, personaId, fechaCambio, usuarioId, ct);
    }

    [Fact]
    public async Task error_inesperado_al_aplicar_queda_pendiente_con_motivo_y_el_lote_sigue()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var lote = new[] { acc[m.P1.Id], acc[m.P2.Id], acc[m.P3.Id] }.Order().ToArray();
        var unica = acc[m.P4.Id];
        var fallan = new HashSet<long> { lote[1], unica };
        await using var f = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
            sv.AddScoped<IAplicacionSalarioReconocido>(sp => new AplicacionQueFalla(new AplicacionSalarioReconocido(), fallan))));
        var rh = Con(f, m.Rh.UsuarioId, m.Inst);

        // Una sola: la aprobacion queda y la accion pasa a pendiente de aplicar con un motivo (sin 500).
        await Json(await Aprobar(m, m.Jefa.UsuarioId, unica), HttpStatusCode.OK);
        var r = await Json(await rh.PostAprobarAsync($"/acciones-personal/{unica}/aprobar"), HttpStatusCode.OK);
        Assert.Equal("FirmadaPendienteAplicar", r.GetProperty("solicitud").GetProperty("estado").GetString());
        var motivo = r.GetProperty("solicitud").GetProperty("motivoRechazo").GetString();
        Assert.False(string.IsNullOrWhiteSpace(motivo));
        Assert.DoesNotContain("falla de prueba", motivo);
        Assert.Null(await Fila(unica, "aplicado_en"));
        Assert.Equal(1L, await Valor("SELECT count(*) FROM bitacora WHERE entidad_id = @id AND accion = 'accion_personal_pendiente_aplicar'",
            ("id", unica.ToString())));

        // Lote de tres con la del medio fallando: tres resultados, las otras dos aplicadas.
        await Json(await Lote(m, m.Jefa.UsuarioId, lote), HttpStatusCode.OK);
        var res = PorId(await Json(await rh.PostAprobarJsonAsync("/acciones-personal/aprobar-lote", new { ids = lote }), HttpStatusCode.OK));
        Assert.Equal(3, res.Count);
        Assert.Equal("Aprobada", res[lote[0]].GetProperty("estado").GetString());
        Assert.Equal("FirmadaPendienteAplicar", res[lote[1]].GetProperty("estado").GetString());
        Assert.Equal("Aprobada", res[lote[2]].GetProperty("estado").GetString());
        Assert.NotNull(await Fila(lote[0], "aplicado_en"));
        Assert.Null(await Fila(lote[1], "aplicado_en"));
        Assert.NotNull(await Fila(lote[2], "aplicado_en"));
    }

    [Fact]
    public async Task rechazar_una_accion_de_escala_exige_al_aprobador_del_nivel_y_no_a_la_destinataria()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];
        var cuerpo = new { motivo = "No procede" };

        // Admin fuera de la cadena: 404 (sin bypass en las clases salariales).
        Assert.Equal(HttpStatusCode.NotFound, (await m.D.Cliente(m.Admin, m.Inst).PostAsJsonAsync($"/acciones-personal/{id}/rechazar", cuerpo)).StatusCode);
        // La destinataria (admin y en el nivel actual): 409.
        var admin = await m.D.Usuario(m.Inst, $"admin-p1r@{m.Codigo}.test", admin: true);
        await Valor("UPDATE usuario SET persona_id = @p WHERE id = @u", ("p", m.P1.Id), ("u", admin));
        await Valor("UPDATE aprobacion_accion SET aprobador_persona_id = @p WHERE solicitud_id = @s AND orden = 1", ("p", m.P1.Id), ("s", id));
        Assert.Equal(HttpStatusCode.Conflict, (await m.D.Cliente(admin, m.Inst).PostAsJsonAsync($"/acciones-personal/{id}/rechazar", cuerpo)).StatusCode);
        // Rh esta en la cadena pero no en el nivel actual: 403.
        Assert.Equal(HttpStatusCode.Forbidden, (await m.D.Cliente(m.Rh.UsuarioId, m.Inst).PostAsJsonAsync($"/acciones-personal/{id}/rechazar", cuerpo)).StatusCode);
        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Null(await Fila(id, "anulado_en"));
    }

    [Fact]
    public async Task traslado_con_plus_sin_version_vigente_queda_pendiente()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P2.Id];
        var (plus, _) = await s.Insumos.Plus(m.Entorno, conVersion: false);
        var comp = await s.Insumos.Escalar<long>(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, monto, respaldo,
                vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
            VALUES (@i, @p, @pl, 1, 5000, 'Acuerdo', @d, 'Aprobado', @u, now(), @r, now()) RETURNING id",
            ("i", m.Inst), ("p", m.P2.Id), ("pl", plus), ("d", SemillaAumentoEscala.A1), ("u", m.Calc), ("r", m.Rev));

        await Json(await Aprobar(m, m.Jefa.UsuarioId, id), HttpStatusCode.OK);
        var r = await Json(await Aprobar(m, m.Rh.UsuarioId, id), HttpStatusCode.OK);
        Assert.Equal("FirmadaPendienteAplicar", r.GetProperty("solicitud").GetProperty("estado").GetString());
        Assert.Null(await Fila(id, "aplicado_en"));
        Assert.Null(await Valor("SELECT vigente_hasta FROM planilla.componente_persona WHERE id = @id", ("id", comp)));
        Assert.Equal(1L, await Valor("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id)));
    }

    [Fact]
    public async Task resolutor_con_la_persona_del_proponente_queda_pendiente()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P2.Id];
        // Tras el envio, el usuario que envio (Calc) queda ligado a la persona de Rh, que firma el ultimo paso con otro usuario.
        await Valor("UPDATE usuario SET persona_id = @p WHERE id = @u", ("p", m.Rh.PersonaId), ("u", m.Calc));

        await Json(await Aprobar(m, m.Jefa.UsuarioId, id), HttpStatusCode.OK);
        var r = await Json(await Aprobar(m, m.Rh.UsuarioId, id), HttpStatusCode.OK);
        Assert.Equal("FirmadaPendienteAplicar", r.GetProperty("solicitud").GetProperty("estado").GetString());
        Assert.Null(await Fila(id, "aplicado_en"));
        Assert.Equal(1L, await Valor("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p", ("p", m.P2.Id)));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    public async Task ascenso_y_aplicacion_de_escala_concurrentes_no_se_bloquean_mutuamente(bool ascensoPrimero, bool ascensoPosterior, bool traslado)
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        // traslado: la persona 2 (AumentoConTraslado); en los dos ordenes el traslado queda acotado al tramo (orden 1 u orden 2).
        var persona = traslado ? m.P2 : m.P1;
        var b = acc[persona.Id];
        await Json(await Aprobar(m, m.Jefa.UsuarioId, b), HttpStatusCode.OK);
        // ascensoPosterior: el ascenso rige DESPUES de rige_desde (decision 2026-12-31: el aumento se conserva en cualquier orden).
        var fechaAscenso = ascensoPosterior ? SemillaAumentoEscala.A2.AddDays(30) : SemillaAumentoEscala.A2;
        var a = await AccionMovimiento(m, persona.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), fechaAscenso);

        // Pool amplio: con el del fixture (MaxPoolSize=1) las dos peticiones se serializarian en el pool.
        await using var f = new FabricaApi(new NpgsqlConnectionStringBuilder(pg.CadenaApp) { MaxPoolSize = 30 }.ConnectionString);
        Task<HttpResponseMessage> Ascenso() => Con(f, m.Jefa.UsuarioId, m.Inst).PostAprobarAsync($"/acciones-personal/{a}/aprobar");
        Task<HttpResponseMessage> Escala() => Con(f, m.Rh.UsuarioId, m.Inst).PostAprobarAsync($"/acciones-personal/{b}/aprobar");

        // Una conexion admin retiene el candado de la PERSONA: cada peticion llega a esperarlo con su propia accion ya bloqueada
        // (el ascenso ademas con su nombramiento nuevo escrito). La cola del advisory lock es FIFO: gana la que llego primero.
        HttpResponseMessage ra, rb;
        await using (var bloqueo = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await bloqueo.OpenAsync();
            var pidBloqueo = bloqueo.ProcessID;
            await using var tx = await bloqueo.BeginTransactionAsync();
            await using (var cmd = new NpgsqlCommand(
                "SELECT pg_advisory_xact_lock(hashtextextended('planilla.salario_global:' || @i::text || ':' || @p::text, 0))", bloqueo, tx))
            {
                cmd.Parameters.AddWithValue("i", m.Inst);
                cmd.Parameters.AddWithValue("p", persona.Id);
                await cmd.ExecuteNonQueryAsync();
            }
            var t1 = ascensoPrimero ? Ascenso() : Escala();
            await EsperarBloqueadas(pidBloqueo, 1);
            var t2 = ascensoPrimero ? Escala() : Ascenso();
            await EsperarBloqueadas(pidBloqueo, 2);
            await tx.CommitAsync();
            (ra, rb) = ascensoPrimero ? (await t1, await t2) : (await t2, await t1);
        }

        // Ninguna muere por bloqueo mutuo (40P01 -> 500): las dos aprobaciones quedan.
        Assert.Equal(HttpStatusCode.OK, ra.StatusCode);
        Assert.Equal(HttpStatusCode.OK, rb.StatusCode);
        Assert.Equal("Aprobada", await Estado(a));
        var estadoB = await Estado(b);
        var aplicada = await Fila(b, "aplicado_en") is not null;
        var anulada = await Fila(b, "anulado_en") is not null;
        if (ascensoPosterior)
        {
            // Tramo ganado: en los dos ordenes la escala se aplica y su fila no se anula.
            Assert.Equal("Aprobada", estadoB);
            Assert.True(aplicada && !anulada);
            if (traslado) await TrasladoAcotado(s, m, b, a, fechaAscenso);
        }
        else if (ascensoPrimero)
        {
            // El ascenso salto la accion de escala (bloqueada por su aplicacion); esta, al obtener la persona, vio la categoria nueva.
            Assert.Equal("Cancelada", estadoB);
            Assert.True(anulada && !aplicada);
            // La cancelo SU PROPIA aplicacion (resuelve Rh), no el ascenso (Jefa): con el ciclo de candados, Postgres abortaba la
            // aplicacion de la escala (40P01) y era el ascenso el que la cancelaba al quedar libre la fila.
            Assert.Equal(m.Rh.UsuarioId, await Valor("SELECT resuelto_por FROM solicitud_accion_personal WHERE id = @id", ("id", b)));
        }
        else
        {
            // La escala se aplico en la categoria vieja antes de que el ascenso (en rige) confirmara: el ascenso la REVIERTE
            // (decision del usuario del 2027-01-01): la accion sigue Aprobada y la fila queda aplicada y anulada con su motivo.
            Assert.Equal("Aprobada", estadoB);
            Assert.True(aplicada && anulada);
            Assert.Equal(AplicacionSalarioReconocido.MotivoReversion, await Fila(b, "motivo_anulacion"));
            if (traslado)
                await TrasladoRevertido(s, m, b,
                    (long)(await Valor("SELECT nombramiento_resultante_id FROM solicitud_accion_personal WHERE id = @id", ("id", a)))!, SemillaAumentoEscala.BaseD2);
        }
        if (!ascensoPosterior && traslado)
        {
            // En los dos ordenes ningun Global rige y el plus incompatible sigue rigiendo desde rige.
            Assert.Equal(0L, await Valor("SELECT count(*) FROM planilla.perfil_pago WHERE persona_id = @p AND esquema = 'Global' AND estado = 'Aprobado'", ("p", persona.Id)));
            var c200 = m.P2.Componentes.Single(c => c.Monto == SemillaAumentoEscala.PlusPersona2SinGlobal);
            Assert.Equal(1L, await Valor(@"SELECT count(*) FROM planilla.componente_persona WHERE persona_id = @p AND plus_id = @pl AND estado = 'Aprobado'
                AND vigente_desde <= @a AND (vigente_hasta IS NULL OR vigente_hasta > @a)", ("p", persona.Id), ("pl", c200.PlusId), ("a", SemillaAumentoEscala.A2)));
        }
        Assert.Equal(0L, await Valor(@"SELECT count(*) FROM planilla.salario_reconocido
            WHERE persona_id = @p AND aplicado_en IS NULL AND anulado_en IS NULL", ("p", persona.Id)));
        // Ninguna quedo pendiente de aplicar por un error de base (I-3 convierte un 40P01 de la escala en ese aviso).
        Assert.Equal(0L, await Valor("SELECT count(*) FROM bitacora WHERE entidad_id = @id AND accion = 'accion_personal_pendiente_aplicar'",
            ("id", b.ToString())));
    }

    // ----- Revision final (C-1, I-1, I3 infra, M-1, pruebas I-2/I-6/M-6) -----

    private async Task<long?> Nivel(long accion) =>
        await Valor("SELECT nivel_actual FROM solicitud_accion_personal WHERE id = @id", ("id", accion)) is int n ? n : null;

    private async Task<long> PasosResueltos(long accion) =>
        (long)(await Valor("SELECT count(*) FROM aprobacion_accion WHERE solicitud_id = @id AND estado <> 'Pendiente'", ("id", accion)))!;

    [Fact]
    public async Task dos_aprobaciones_simultaneas_del_aprobador_del_nivel_uno_no_completan_la_cadena()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];

        // Pool amplio: con el del fixture (MaxPoolSize=1) las dos peticiones se serializarian en el pool.
        await using var f = new FabricaApi(new NpgsqlConnectionStringBuilder(pg.CadenaApp) { MaxPoolSize = 30 }.ConnectionString);
        var jefa = Con(f, m.Jefa.UsuarioId, m.Inst);
        Task<HttpResponseMessage> Aprobacion() => jefa.PostAprobarAsync($"/acciones-personal/{id}/aprobar");

        // Las dos peticiones de la Jefa ya pasaron la elegibilidad (nivel 1) y esperan el candado de la fila de la accion.
        HttpResponseMessage primera, segunda;
        await using (var bloqueo = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await bloqueo.OpenAsync();
            var pidBloqueo = bloqueo.ProcessID;
            await using var tx = await bloqueo.BeginTransactionAsync();
            await using (var cmd = new NpgsqlCommand("SELECT 1 FROM solicitud_accion_personal WHERE id = @id FOR UPDATE", bloqueo, tx))
            {
                cmd.Parameters.AddWithValue("id", id);
                await cmd.ExecuteScalarAsync();
            }
            var t1 = Aprobacion();
            await EsperarBloqueadas(pidBloqueo, 1);
            var t2 = Aprobacion();
            await EsperarBloqueadas(pidBloqueo, 2);
            await tx.CommitAsync();
            primera = await t1;
            segunda = await t2;
        }

        // Solo una aprueba el nivel 1; la otra NO cae al paso del nivel 2 (antes: fallback al primer pendiente del nivel).
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, new[] { primera.StatusCode, segunda.StatusCode }.Order().ToArray());
        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Equal(2L, await Nivel(id));
        Assert.Equal(1L, await PasosResueltos(id));
        Assert.Equal("Pendiente", await Valor("SELECT estado FROM aprobacion_accion WHERE solicitud_id = @id AND orden = 2", ("id", id)));
        Assert.Null(await Fila(id, "aplicado_en"));
    }

    [Fact]
    public async Task el_repositorio_no_marca_el_paso_de_otro_aprobador_en_una_salarial()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];
        Task<ResultadoResolucionAccion> Aprobar(long? persona, long usuario) =>
            s.EnAlcance<ISolicitudAccionPersonalRepositorio, ResultadoResolucionAccion>(m.Inst,
                r => r.AprobarAsync(m.Inst, id, persona, usuario, CancellationToken.None));
        Task<ResultadoResolucionAccion> Rechazar(long? persona, long usuario) =>
            s.EnAlcance<ISolicitudAccionPersonalRepositorio, ResultadoResolucionAccion>(m.Inst,
                r => r.RechazarAsync(m.Inst, id, persona, usuario, "No procede", CancellationToken.None));

        // La misma secuencia que dos peticiones simultaneas que ya pasaron la elegibilidad del endpoint con el nivel 1.
        Assert.Equal(ResultadoResolucionAccion.Resuelta, await Aprobar(m.Jefa.PersonaId, m.Jefa.UsuarioId));
        Assert.Equal(ResultadoResolucionAccion.NoEsAprobador, await Aprobar(m.Jefa.PersonaId, m.Jefa.UsuarioId));
        Assert.Equal(ResultadoResolucionAccion.NoEsAprobador, await Rechazar(m.Jefa.PersonaId, m.Jefa.UsuarioId));
        // Sin persona (admin sin persona ligada): tampoco hay fallback en las salariales.
        Assert.Equal(ResultadoResolucionAccion.NoEsAprobador, await Aprobar(null, m.Admin));
        Assert.Equal(ResultadoResolucionAccion.NoEsAprobador, await Rechazar(null, m.Admin));
        // Separacion de deberes revalidada con la fila bloqueada: quien envio (Calc) no resuelve aunque traiga la persona del nivel.
        Assert.Equal(ResultadoResolucionAccion.NoEsAprobador, await Aprobar(m.Rh.PersonaId, m.Calc));
        Assert.Equal(ResultadoResolucionAccion.NoEsAprobador, await Rechazar(m.Rh.PersonaId, m.Calc));
        // La destinataria tampoco, aunque estuviera en el nivel actual.
        await Valor("UPDATE aprobacion_accion SET aprobador_persona_id = @p WHERE solicitud_id = @s AND orden = 2", ("p", m.P1.Id), ("s", id));
        Assert.Equal(ResultadoResolucionAccion.NoEsAprobador, await Aprobar(m.P1.Id, m.Rh.UsuarioId));
        Assert.Equal(ResultadoResolucionAccion.NoEsAprobador, await Rechazar(m.P1.Id, m.Rh.UsuarioId));

        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Equal(2L, await Nivel(id));
        Assert.Equal(1L, await PasosResueltos(id));
        Assert.Null(await Fila(id, "aplicado_en"));
        Assert.Null(await Fila(id, "anulado_en"));
    }

    [Fact]
    public async Task rechazar_en_aprobacion_tampoco_lo_hace_quien_envio()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];
        // Calc (quien envio) ligado a la persona del nivel actual.
        await Valor("UPDATE usuario SET persona_id = @p WHERE id = @u", ("p", m.Jefa.PersonaId), ("u", m.Calc));
        Assert.Equal(HttpStatusCode.Conflict,
            (await m.D.Cliente(m.Calc, m.Inst).PostAsJsonAsync($"/acciones-personal/{id}/rechazar", new { motivo = "No procede" })).StatusCode);
        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Null(await Fila(id, "anulado_en"));
    }

    [Fact]
    public async Task cancelar_una_salarial_en_aprobacion_exige_a_quien_envio_o_planilla_calcular()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];

        // El admin de institucion (sin planilla.calcular) ya no cancela por bypass: 403. Tampoco una admin que es la destinataria.
        Assert.Equal(HttpStatusCode.Forbidden, (await m.D.Cliente(m.Admin, m.Inst).PostAsync($"/acciones-personal/{id}/cancelar", null)).StatusCode);
        var adminP1 = await m.D.Usuario(m.Inst, $"admin-p1c@{m.Codigo}.test", admin: true);
        await Valor("UPDATE usuario SET persona_id = @p WHERE id = @u", ("p", m.P1.Id), ("u", adminP1));
        Assert.Equal(HttpStatusCode.Forbidden, (await m.D.Cliente(adminP1, m.Inst).PostAsync($"/acciones-personal/{id}/cancelar", null)).StatusCode);
        // Un aprobador de la cadena tampoco (no la envio ni calcula planilla): no le revela nada.
        Assert.Equal(HttpStatusCode.NotFound,
            (await m.D.Cliente(m.Jefa.UsuarioId, m.Inst).PostAsync($"/acciones-personal/{id}/cancelar", null)).StatusCode);
        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Null(await Fila(id, "anulado_en"));

        // Quien la envio (Calc, que ademas tiene planilla.calcular) si.
        Assert.Equal(HttpStatusCode.NoContent, (await m.D.Cliente(m.Calc, m.Inst).PostAsync($"/acciones-personal/{id}/cancelar", null)).StatusCode);
        Assert.Equal("Cancelada", await Estado(id));
        Assert.NotNull(await Fila(id, "anulado_en"));

        // Otro usuario con planilla.calcular que no la envio tambien puede (es quien envia a firmar).
        var id2 = acc[m.P2.Id];
        var otroCalc = await m.D.UsuarioPlanilla(m.Inst, $"calc2@{m.Codigo}.test", "ver", "calcular");
        Assert.Equal(HttpStatusCode.NoContent, (await m.D.Cliente(otroCalc, m.Inst).PostAsync($"/acciones-personal/{id2}/cancelar", null)).StatusCode);
        Assert.Equal("Cancelada", await Estado(id2));
    }

    [Fact]
    public async Task otra_institucion_no_rechaza_ni_cancela()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var a = await s.Crear();
        var accA = await GenerarYEnviar(s, a);
        var b = await s.Crear();
        var id = accA[a.P1.Id];
        var pendiente = (await GenerarYEnviar(s, b, enviar: false)).Values.First();

        Assert.Equal(HttpStatusCode.NotFound, (await b.D.Cliente(b.Jefa.UsuarioId, b.Inst)
            .PostAsJsonAsync($"/acciones-personal/{id}/rechazar", new { motivo = "No procede" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.D.Cliente(b.Admin, b.Inst)
            .PostAsJsonAsync($"/acciones-personal/{id}/rechazar", new { motivo = "No procede" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.D.Cliente(b.Calc, b.Inst).PostAsync($"/acciones-personal/{id}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.D.Cliente(b.Admin, b.Inst).PostAsync($"/acciones-personal/{id}/cancelar", null)).StatusCode);
        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Null(await Fila(id, "anulado_en"));
        // Y a la inversa con una PendienteEnviar de B.
        Assert.Equal(HttpStatusCode.NotFound, (await a.D.Cliente(a.Calc, a.Inst).PostAsync($"/acciones-personal/{pendiente}/cancelar", null)).StatusCode);
        Assert.Equal("PendienteEnviar", await Estado(pendiente));
        Assert.Null(await Fila(pendiente, "anulado_en"));
    }

    [Fact]
    public async Task lote_que_termina_cancelado_por_cambio_de_categoria_no_se_reporta_aprobada()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];
        await Json(await Aprobar(m, m.Jefa.UsuarioId, id), HttpStatusCode.OK);
        // La persona pasa a la categoria D por fuera del flujo de acciones (sin barrido de cancelacion): la accion sigue viva.
        await s.Trasladar(m, m.P1.Id, m.P1.NombramientoId, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2);
        Assert.Equal("EnAprobacion", await Estado(id));

        var r = PorId(await Json(await Lote(m, m.Rh.UsuarioId, [id]), HttpStatusCode.OK));
        Assert.Equal("cancelada_por_categoria", r[id].GetProperty("codigo").GetString());
        Assert.Equal("Cancelada", r[id].GetProperty("estado").GetString());
        Assert.Equal("Cancelada", await Estado(id));
        Assert.NotNull(await Fila(id, "anulado_en"));
    }

    /// <summary>Doble de la aplicacion cuyo AnularAsync falla (como si faltara el esquema planilla); el resto delega.</summary>
    private sealed class AnularQueFalla(IAplicacionSalarioReconocido real) : IAplicacionSalarioReconocido
    {
        public Task<ResultadoResolucionAccion> AplicarAsync(Gente360.Infraestructura.Persistencia.Gente360DbContext general, long inst,
            SolicitudAccionPersonal sol, long? usuarioId, CancellationToken ct) => real.AplicarAsync(general, inst, sol, usuarioId, ct);

        public Task AnularAsync(Gente360.Infraestructura.Persistencia.Gente360DbContext general, long inst, long accionId, CancellationToken ct) =>
            throw new InvalidOperationException("planilla.salario_reconocido no existe");

        public Task CancelarPorCambioCategoriaAsync(Gente360.Infraestructura.Persistencia.Gente360DbContext general, long inst, long personaId,
            long? categoriaNueva, DateOnly fechaCambio, long? usuarioId, CancellationToken ct) =>
            real.CancelarPorCambioCategoriaAsync(general, inst, personaId, categoriaNueva, fechaCambio, usuarioId, ct);

        public Task AcotarPorCambioCategoriaAsync(Gente360.Infraestructura.Persistencia.Gente360DbContext general, long inst, long personaId,
            DateOnly fechaCambio, long? usuarioId, CancellationToken ct) =>
            real.AcotarPorCambioCategoriaAsync(general, inst, personaId, fechaCambio, usuarioId, ct);
    }

    [Fact]
    public async Task rechazar_y_cancelar_una_accion_no_salarial_no_tocan_el_salario_reconocido()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var rechazo = await AccionMovimiento(m, m.P1.Id, ClaseMovimiento.Traslado, await s.Plaza(m, m.CategoriaC), SemillaAumentoEscala.A2);
        var cancelo = await AccionMovimiento(m, m.P2.Id, ClaseMovimiento.Traslado, await s.Plaza(m, m.CategoriaC), SemillaAumentoEscala.A2);
        await using var f = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
            sv.AddScoped<IAplicacionSalarioReconocido>(sp => new AnularQueFalla(new AplicacionSalarioReconocido()))));

        await Json(await Con(f, m.Jefa.UsuarioId, m.Inst).PostAsJsonAsync($"/acciones-personal/{rechazo}/rechazar", new { motivo = "No procede" }),
            HttpStatusCode.OK);
        Assert.Equal("Rechazada", await Estado(rechazo));
        Assert.Equal(HttpStatusCode.NoContent, (await Con(f, m.Admin, m.Inst).PostAsync($"/acciones-personal/{cancelo}/cancelar", null)).StatusCode);
        Assert.Equal("Cancelada", await Estado(cancelo));
    }

    [Fact]
    public async Task sin_el_servicio_salarial_una_accion_salarial_no_se_rechaza_en_silencio()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var acc = await GenerarYEnviar(s, m);
        var id = acc[m.P1.Id];
        await using var f = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
            sv.RemoveAll<IAplicacionSalarioReconocido>()));

        // Falla cerrado: no deja la accion Rechazada con su fila viva.
        await using (var scope = f.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(m.Inst);
            var repo = scope.ServiceProvider.GetRequiredService<ISolicitudAccionPersonalRepositorio>();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                repo.RechazarAsync(m.Inst, id, m.Jefa.PersonaId, m.Jefa.UsuarioId, "No procede", CancellationToken.None));
        }
        Assert.Equal("EnAprobacion", await Estado(id));
        Assert.Null(await Fila(id, "anulado_en"));
    }

    /// <summary>Revision de carrera que siempre falla (tambien la "segura").</summary>
    private sealed class RevisionQueFalla : Gente360.Infraestructura.Carrera.IRevisionPorMovimiento
    {
        public Task ProcesarAsync(Gente360.Infraestructura.Carrera.MovimientoPersonal movimiento, CancellationToken ct) =>
            throw new InvalidOperationException("falla de revision");
        public Task ProcesarSeguroAsync(Gente360.Infraestructura.Carrera.MovimientoPersonal movimiento, CancellationToken ct) =>
            throw new InvalidOperationException("falla de revision");
    }

    [Fact]
    public async Task falla_de_revision_de_carrera_tras_commit_no_cambia_el_resultado()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var ascenso = await AccionMovimiento(m, m.P3.Id, ClaseMovimiento.Ascenso, await s.Plaza(m, m.CategoriaD), SemillaAumentoEscala.A2);
        await using var f = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
            sv.AddScoped<Gente360.Infraestructura.Carrera.IRevisionPorMovimiento, RevisionQueFalla>()));

        var r = await Json(await Con(f, m.Jefa.UsuarioId, m.Inst).PostAprobarAsync($"/acciones-personal/{ascenso}/aprobar"), HttpStatusCode.OK);
        Assert.Equal("Aprobada", r.GetProperty("solicitud").GetProperty("estado").GetString());
        Assert.Equal(JsonValueKind.Number, r.GetProperty("solicitud").GetProperty("nombramientoResultanteId").ValueKind);
        Assert.Equal("Aprobada", await Estado(ascenso));
        Assert.NotNull(await Valor("SELECT nombramiento_resultante_id FROM solicitud_accion_personal WHERE id = @id", ("id", ascenso)));
        Assert.Equal(0L, await Valor("SELECT count(*) FROM bitacora WHERE entidad_id = @id AND accion = 'accion_personal_pendiente_aplicar'",
            ("id", ascenso.ToString())));
    }

    [Fact]
    public async Task reingreso_a_la_misma_categoria_despues_de_rige_aplica_la_fila_solo_en_el_tramo_ganado()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        // Escala retroactiva: la fila rige en el pasado (antes de hoy). Decision del usuario (2026-12-31): la aplicacion mira el
        // nombramiento vigente en rige_desde; si entonces estaba en la categoria, el tramo hasta el cambio esta ganado.
        var hoy = DateOnly.FromDateTime(DateTime.Today);
        var rige = hoy.AddDays(-200);
        var salida = await s.Accion(m, m.P1.Id, estado: EstadoSolicitudAccion.FirmadaPendienteAplicar);
        await s.Reconocido(m, new SemillaAumentoEscala.FilaReconocida(salida, m.P1.Id, m.P1.NombramientoId, m.CategoriaC, m.Escala2,
            ResultadoAumento.Aumento, EsquemaSalarial.Compuesto, EsquemaSalarial.Compuesto, SemillaAumentoEscala.BaseC1, SemillaAumentoEscala.BaseC2, rige));
        // X -> Y -> X: sale de C a D despues de rige y vuelve a C (nueva permanencia que empieza despues de rige).
        var enD = await s.Trasladar(m, m.P1.Id, m.P1.NombramientoId, await s.Plaza(m, m.CategoriaD), rige.AddDays(30));
        await s.Trasladar(m, m.P1.Id, enD, await s.Plaza(m, m.CategoriaC), rige.AddDays(60));

        // Control: P3 solo se traslada dentro de C (la permanencia sigue desde 2020): la misma fila se aplica.
        var sigue = await s.Accion(m, m.P3.Id, estado: EstadoSolicitudAccion.FirmadaPendienteAplicar);
        await s.Reconocido(m, new SemillaAumentoEscala.FilaReconocida(sigue, m.P3.Id, m.P3.NombramientoId, m.CategoriaC, m.Escala2,
            ResultadoAumento.Aumento, EsquemaSalarial.Compuesto, EsquemaSalarial.Compuesto, SemillaAumentoEscala.BaseC1, SemillaAumentoEscala.BaseC2, rige));
        await s.Trasladar(m, m.P3.Id, m.P3.NombramientoId, await s.Plaza(m, m.CategoriaC), rige.AddDays(60));

        Task<ResultadoResolucionAccion> Reaplicar(long id) => s.EnAlcance<ISolicitudAccionPersonalRepositorio, ResultadoResolucionAccion>(m.Inst,
            r => r.ReaplicarNombramientoAsync(m.Inst, id, m.Admin, CancellationToken.None));

        // Cambio de categoria ANTES de rige (P2 pasa a D diez dias antes): nunca estuvo en C en rige, la accion se anula como antes.
        var antes = await s.Accion(m, m.P2.Id, estado: EstadoSolicitudAccion.FirmadaPendienteAplicar);
        await s.Reconocido(m, new SemillaAumentoEscala.FilaReconocida(antes, m.P2.Id, m.P2.NombramientoId, m.CategoriaC, m.Escala2,
            ResultadoAumento.Aumento, EsquemaSalarial.Compuesto, EsquemaSalarial.Compuesto, SemillaAumentoEscala.BaseC1, SemillaAumentoEscala.BaseC2, rige));
        await s.Trasladar(m, m.P2.Id, m.P2.NombramientoId, await s.Plaza(m, m.CategoriaD), rige.AddDays(-10));

        Assert.Equal(ResultadoResolucionAccion.Resuelta, await Reaplicar(salida));
        Assert.Equal("Aprobada", await Estado(salida));
        Assert.NotNull(await Fila(salida, "aplicado_en"));
        Assert.Null(await Fila(salida, "anulado_en"));
        // Cuenta solo en [rige, salida a D); al volver a C la permanencia nueva no la ve.
        Assert.Equal(SemillaAumentoEscala.BaseC2, (await Base(s, m, m.P1.NombramientoId, rige.AddDays(29)))!.Monto);
        Assert.Null(await Base(s, m, m.P1.NombramientoId, rige.AddDays(30)));
        var regreso = (long)(await Valor("SELECT id FROM nombramiento WHERE persona_id = @p AND vigencia_desde = @d", ("p", m.P1.Id), ("d", rige.AddDays(60))))!;
        Assert.Equal(OrigenSalarioReconocido.EscalaDePartida, (await Base(s, m, regreso, rige.AddDays(70)))!.Origen);

        // Revision M-2: sin nombramiento el dia de rige (cese diez dias antes): queda pendiente con su motivo propio, sin escribir.
        var cesada = await s.Accion(m, m.P4.Id, estado: EstadoSolicitudAccion.FirmadaPendienteAplicar);
        await s.Reconocido(m, new SemillaAumentoEscala.FilaReconocida(cesada, m.P4.Id, m.P4.NombramientoId, m.CategoriaC, m.Escala2,
            ResultadoAumento.Aumento, EsquemaSalarial.Global, EsquemaSalarial.Global, SemillaAumentoEscala.GlobalC1, SemillaAumentoEscala.GlobalC2, rige));
        await s.Cerrar(m, m.P4.NombramientoId, rige.AddDays(-10));
        Assert.Equal(ResultadoResolucionAccion.SinVigenteEnRigeAlAplicar, await Reaplicar(cesada));
        Assert.Equal("FirmadaPendienteAplicar", await Estado(cesada));
        Assert.Equal(Gente360.Infraestructura.AccionesPersonal.SolicitudAccionPersonalRepositorio.MotivoSinVigenteEnRige,
            await Valor("SELECT motivo_rechazo FROM solicitud_accion_personal WHERE id = @id", ("id", cesada)));
        Assert.Null(await Fila(cesada, "aplicado_en"));
        Assert.Null(await Fila(cesada, "anulado_en"));

        Assert.Equal(ResultadoResolucionAccion.CategoriaCambiadaAlAplicar, await Reaplicar(antes));
        Assert.Equal("Cancelada", await Estado(antes));
        Assert.NotNull(await Fila(antes, "anulado_en"));
        Assert.Null(await Fila(antes, "aplicado_en"));

        Assert.Equal(ResultadoResolucionAccion.Resuelta, await Reaplicar(sigue));
        Assert.Equal("Aprobada", await Estado(sigue));
        Assert.NotNull(await Fila(sigue, "aplicado_en"));
    }
}
