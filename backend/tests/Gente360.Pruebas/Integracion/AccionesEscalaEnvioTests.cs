using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Organigrama;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Planillas.AumentoEscala;
using Gente360.Pruebas.Planillas;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Inc 38 (§7.4, §8): enviar a firmar en lote las acciones generadas por la escala (cadena por clave), sin que el remitente
/// ni la persona destinataria firmen; indice y detalle sin montos salvo planilla.ver o aprobador; cancelar una pendiente de enviar.
/// </summary>
public class AccionesEscalaEnvioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode esperado)
    {
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode}: {texto}");
        return JsonDocument.Parse(texto).RootElement.Clone();
    }

    private static Task<HttpResponseMessage> Enviar(HttpClient c, IEnumerable<long> ids) =>
        c.PostAsJsonAsync("/acciones-personal/enviar", new { ids = ids.ToArray() });

    /// <summary>Genera las acciones de la escala 2 (el generador es un usuario distinto de quien las envia) y devuelve sus ids.</summary>
    private static async Task<List<long>> Generar(SemillaAumentoEscala s, SemillaAumentoEscala.Mundo m, long? actor = null)
    {
        var r = await s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(m.Inst,
            g => g.GenerarAsync(m.Inst, m.Escala2, actor ?? m.EscalaCreadaPor, CancellationToken.None));
        Assert.Equal(4, r.Generadas);
        await using var db = m.D.Admin();
        return await db.SolicitudesAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == m.Inst && x.EscalaNumero == 2).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync();
    }

    /// <summary>Usuario con planilla.ver + calcular confirmados y ligado a la persona dada.</summary>
    private static async Task<long> CalculaConPersona(SemillaAumentoEscala.Mundo m, long personaId)
    {
        var id = await m.D.UsuarioPoblacion(m.Inst, $"rem-{Guid.NewGuid():N}@{m.Codigo}.test", personaId,
            (RecursosReservados.Planilla, "ver"), (RecursosReservados.Planilla, "calcular"));
        var custodio = await m.D.Custodio(m.Inst, $"cus-{Guid.NewGuid():N}@{m.Codigo}.test");
        await using var db = m.D.Admin();
        foreach (var accion in new[] { "ver", "calcular" })
            db.AccesosReservados.Add(new AccesoReservado
            {
                InstitucionId = m.Inst, UsuarioId = id, Recurso = RecursosReservados.Planilla, Accion = accion,
                Estado = EstadoAccesoReservado.Confirmado, ConfirmadoPor = custodio, ConfirmadoEn = DateTimeOffset.UtcNow,
            });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<long> PersonaSuelta(SemillaAumentoEscala.Mundo m)
    {
        await using var db = m.D.Admin();
        var p = new Gente360.Dominio.Expediente.Persona
        {
            InstitucionId = m.Inst, TipoIdentificacion = Gente360.Dominio.Expediente.TipoIdentificacion.Cedula,
            NumeroIdentificacion = "7" + Guid.NewGuid().ToString("N")[..9], Nombre = "Suplente", PrimerApellido = "Escala",
            Estado = Gente360.Dominio.Expediente.EstadoPersona.Activo, FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<string?> Escalar(SemillaAumentoEscala.Mundo m, string sql, long id)
    {
        await using var db = m.D.Admin();
        var cn = (NpgsqlConnection)db.Database.GetDbConnection();
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("id", id);
        return (await cmd.ExecuteScalarAsync())?.ToString();
    }

    [Fact]
    public async Task sin_salario_reconocido_vivo_no_se_envia_por_clave()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var ids = await Generar(s, m);
        var sinFila = ids[0];
        var fila = long.Parse((await Escalar(m, "SELECT id FROM planilla.salario_reconocido WHERE accion_id = @id", sinFila))!);
        await s.Anular(m, fila);

        var r = await Json(await Enviar(m.D.Cliente(m.Calc, m.Inst), ids), HttpStatusCode.OK);
        Assert.Equal(3, r.GetProperty("enviadas").GetArrayLength());
        var n = Assert.Single(r.GetProperty("noEnviadas").EnumerateArray());
        Assert.Equal(sinFila, n.GetProperty("id").GetInt64());
        Assert.Equal("sin_salario_reconocido", n.GetProperty("codigo").GetString());
        Assert.Equal("PendienteEnviar", await Escalar(m, "SELECT estado FROM solicitud_accion_personal WHERE id = @id", sinFila));
        Assert.Equal("0", await Escalar(m, "SELECT count(*) FROM aprobacion_accion WHERE solicitud_id = @id", sinFila));
    }

    [Fact]
    public async Task enviar_pasa_a_aprobacion_con_snapshot_y_remitente()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var ids = await Generar(s, m);
        var calc = m.D.Cliente(m.Calc, m.Inst);

        var r = await Json(await Enviar(calc, ids), HttpStatusCode.OK);
        Assert.Equal(4, r.GetProperty("enviadas").GetArrayLength());
        Assert.Equal(0, r.GetProperty("noEnviadas").GetArrayLength());
        Assert.All(r.GetProperty("enviadas").EnumerateArray(), e => Assert.Equal("EnAprobacion", e.GetProperty("estado").GetString()));
        Assert.Equal(ids, r.GetProperty("enviadas").EnumerateArray().Select(e => e.GetProperty("id").GetInt64()).ToList());

        foreach (var id in ids)
        {
            var d = await Json(await calc.GetAsync($"/acciones-personal/{id}"), HttpStatusCode.OK);
            var sol = d.GetProperty("solicitud");
            Assert.Equal("EnAprobacion", sol.GetProperty("estado").GetString());
            Assert.Equal(m.Calc, sol.GetProperty("solicitadoPor").GetInt64());
            Assert.Equal(1, sol.GetProperty("nivelActual").GetInt32());
            var cadena = d.GetProperty("cadena").EnumerateArray().ToList();
            Assert.Equal(2, cadena.Count);
            Assert.Equal(m.Jefa.PersonaId, cadena[0].GetProperty("aprobadorPersonaId").GetInt64());
            Assert.Equal(m.Rh.PersonaId, cadena[1].GetProperty("aprobadorPersonaId").GetInt64());
        }

        await using (var db = m.D.Admin())
        {
            var b = await db.Bitacora.AsNoTracking()
                .Where(x => x.InstitucionId == m.Inst && x.Accion == "accion_personal_propuesta").ToListAsync();
            Assert.Equal(4, b.Count);
            Assert.All(b, x =>
            {
                Assert.Equal(m.Calc, x.UsuarioId);
                Assert.Equal(2, JsonDocument.Parse(x.ValorNuevo!).RootElement.GetProperty("escalaNumero").GetInt32());
                Assert.DoesNotContain("840000", x.ValorNuevo);
            });
        }

        var bandeja = await Json(await m.D.Cliente(m.Jefa.UsuarioId, m.Inst).GetAsync("/acciones-personal/bandeja"), HttpStatusCode.OK);
        var items = bandeja.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(4, items.Count);
        Assert.All(items, i => Assert.Contains(i.GetProperty("clase").GetString(), new[] { "AumentoEscala", "ActualizacionInformacion" }));
    }

    [Fact]
    public async Task remitente_en_la_cadena_no_se_envia()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var ids = await Generar(s, m);
        var remitente = await CalculaConPersona(m, m.Rh.PersonaId);
        var c = m.D.Cliente(remitente, m.Inst);

        var r = await Json(await Enviar(c, ids), HttpStatusCode.OK);
        Assert.Equal(0, r.GetProperty("enviadas").GetArrayLength());
        var no = r.GetProperty("noEnviadas").EnumerateArray().ToList();
        Assert.Equal(4, no.Count);
        Assert.All(no, n =>
        {
            Assert.Equal("remitente_en_cadena", n.GetProperty("codigo").GetString());
            Assert.EndsWith("use otro remitente o registre una delegaci\u00f3n de aprobaci\u00f3n.", n.GetProperty("mensaje").GetString());
        });
        await using (var db = m.D.Admin())
        {
            var acciones = await db.SolicitudesAccionPersonal.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync();
            Assert.All(acciones, a =>
            {
                Assert.Equal(Gente360.Dominio.Expediente.AccionesPersonal.EstadoSolicitudAccion.PendienteEnviar, a.Estado);
                Assert.EndsWith("registre una delegaci\u00f3n de aprobaci\u00f3n.", a.MotivoRechazo);
            });
            Assert.False(await db.AprobacionesAccion.AnyAsync(x => ids.Contains(x.SolicitudId)));
        }

        // Una delegacion vigente Rh -> Suplente (Todos) resuelve el conflicto: el paso 2 lo firma el suplente.
        var suplente = await PersonaSuelta(m);
        await using (var db = m.D.Admin())
        {
            db.DelegacionesAprobacion.Add(new DelegacionAprobacion
            {
                InstitucionId = m.Inst, PersonaDeleganteId = m.Rh.PersonaId, PersonaSuplenteId = suplente, Alcance = AlcanceDelegacion.Todos,
                VigenciaDesde = new DateOnly(2025, 1, 1), Motivo = MotivoDelegacion.Vacaciones, Origen = OrigenDelegacion.Manual,
                FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var r2 = await Json(await Enviar(c, ids), HttpStatusCode.OK);
        Assert.Equal(4, r2.GetProperty("enviadas").GetArrayLength());
        var d = await Json(await c.GetAsync($"/acciones-personal/{ids[0]}"), HttpStatusCode.OK);
        var cadena = d.GetProperty("cadena").EnumerateArray().ToList();
        Assert.Equal(2, cadena.Count);
        Assert.Equal(m.Jefa.PersonaId, cadena[0].GetProperty("aprobadorPersonaId").GetInt64());
        Assert.Equal(suplente, cadena[1].GetProperty("aprobadorPersonaId").GetInt64());
        Assert.Equal(JsonValueKind.Null, d.GetProperty("solicitud").GetProperty("motivoRechazo").ValueKind);
    }

    [Fact]
    public async Task destinatario_en_cadena_no_se_envia()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        // La persona destinataria de la accion es la Jefa (paso 1 de la cadena).
        var accion = await s.Accion(m, m.Jefa.PersonaId);

        var r = await Json(await Enviar(m.D.Cliente(m.Calc, m.Inst), [accion]), HttpStatusCode.OK);
        Assert.Equal(0, r.GetProperty("enviadas").GetArrayLength());
        var n = Assert.Single(r.GetProperty("noEnviadas").EnumerateArray());
        Assert.Equal(accion, n.GetProperty("id").GetInt64());
        Assert.Equal("destinatario_en_cadena", n.GetProperty("codigo").GetString());
        Assert.Equal("PendienteEnviar", await Escalar(m, "SELECT estado FROM solicitud_accion_personal WHERE id = @id", accion));
    }

    [Fact]
    public async Task enviar_exige_planilla_calcular()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var ids = await Generar(s, m);
        var otra = await s.Crear();
        var idsOtra = await Generar(s, otra);
        var calc = m.D.Cliente(m.Calc, m.Inst);

        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(m.Entorno.CVer, ids)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(m.D.Cliente(m.Admin, m.Inst), ids)).StatusCode);
        Assert.Equal("PendienteEnviar", await Escalar(m, "SELECT estado FROM solicitud_accion_personal WHERE id = @id", ids[0]));

        var ajena = await Json(await Enviar(calc, [idsOtra[0]]), HttpStatusCode.OK);
        Assert.Equal("no_encontrada", Assert.Single(ajena.GetProperty("noEnviadas").EnumerateArray()).GetProperty("codigo").GetString());
        Assert.Equal("PendienteEnviar", await Escalar(otra, "SELECT estado FROM solicitud_accion_personal WHERE id = @id", idsOtra[0]));

        await Json(await Enviar(calc, [ids[0]]), HttpStatusCode.OK);
        var reenvio = await Json(await Enviar(calc, [ids[0]]), HttpStatusCode.OK);
        Assert.Equal("estado_invalido", Assert.Single(reenvio.GetProperty("noEnviadas").EnumerateArray()).GetProperty("codigo").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await Enviar(calc, Enumerable.Range(1, 201).Select(i => (long)i))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Enviar(calc, [])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Enviar(calc, [ids[1], ids[1]])).StatusCode);
    }

    [Fact]
    public async Task indice_sin_planilla_ver_no_lleva_montos()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var ids = await Generar(s, m);
        // La accion cuyo salario nuevo es 840000 (aumento compuesto en C).
        long accion;
        await using (var db = m.D.Admin())
            accion = await db.Database.SqlQueryRaw<long>(
                "SELECT accion_id AS \"Value\" FROM planilla.salario_reconocido WHERE institucion_id = {0} AND monto_nuevo = 840000", m.Inst).FirstAsync();
        Assert.Contains(accion, ids);

        var admin = m.D.Cliente(m.Admin, m.Inst);
        var r = await admin.GetAsync("/acciones-personal");
        var texto = await r.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.DoesNotContain("840000", texto);
        Assert.DoesNotContain("1050000", texto);
        var item = JsonDocument.Parse(texto).RootElement.EnumerateArray().Single(x => x.GetProperty("id").GetInt64() == accion);
        Assert.Equal(2, item.GetProperty("escalaNumero").GetInt32());
        Assert.Equal("AumentoEscala", item.GetProperty("claseMovimiento").GetString());

        var dAdmin = await admin.GetAsync($"/acciones-personal/{accion}");
        var tAdmin = await dAdmin.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, dAdmin.StatusCode);
        Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(tAdmin).RootElement.GetProperty("salario").ValueKind);
        Assert.DoesNotContain("840000", tAdmin);

        // Ver (planilla.ver) siendo proponente ve el bloque de salario.
        await using (var db = m.D.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE solicitud_accion_personal SET solicitado_por = {0} WHERE id = {1}", m.Ver, accion);
        var dVer = await Json(await m.Entorno.CVer.GetAsync($"/acciones-personal/{accion}"), HttpStatusCode.OK);
        var salario = dVer.GetProperty("salario");
        Assert.Equal("840000.00", salario.GetProperty("montoNuevo").GetString());
        Assert.Equal("800000.00", salario.GetProperty("montoAnterior").GetString());
        Assert.Equal(2, salario.GetProperty("escalaNumero").GetInt32());

        // Tras enviarla, la Jefa (aprobadora, sin planilla.ver) tambien ve el bloque de salario.
        await Json(await Enviar(m.D.Cliente(m.Calc, m.Inst), [accion]), HttpStatusCode.OK);
        var dJefa = await Json(await m.D.Cliente(m.Jefa.UsuarioId, m.Inst).GetAsync($"/acciones-personal/{accion}"), HttpStatusCode.OK);
        Assert.Equal("840000.00", dJefa.GetProperty("salario").GetProperty("montoNuevo").GetString());
    }

    [Fact]
    public async Task pendientes_de_enviar_las_ve_quien_calcula()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        await Generar(s, m);

        var calc = await Json(await m.D.Cliente(m.Calc, m.Inst).GetAsync("/acciones-personal?estado=PendienteEnviar"), HttpStatusCode.OK);
        Assert.Equal(4, calc.GetArrayLength());
        Assert.All(calc.EnumerateArray(), x => Assert.Equal("PendienteEnviar", x.GetProperty("estado").GetString()));

        var ver = await Json(await m.Entorno.CVer.GetAsync("/acciones-personal?estado=PendienteEnviar"), HttpStatusCode.OK);
        Assert.Equal(0, ver.GetArrayLength());

        // Sin planilla.calcular tampoco ve el detalle de una accion ajena.
        var id = calc.EnumerateArray().First().GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await m.Entorno.CVer.GetAsync($"/acciones-personal/{id}")).StatusCode);
    }

    [Fact]
    public async Task cancelar_una_pendiente_de_enviar()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var ids = await Generar(s, m);

        Assert.Equal(HttpStatusCode.NotFound, (await m.Entorno.CVer.PostAsync($"/acciones-personal/{ids[0]}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await m.D.Cliente(m.Admin, m.Inst).PostAsync($"/acciones-personal/{ids[0]}/cancelar", null)).StatusCode);

        var r = await m.D.Cliente(m.Calc, m.Inst).PostAsync($"/acciones-personal/{ids[0]}/cancelar", null);
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal("Cancelada", await Escalar(m, "SELECT estado FROM solicitud_accion_personal WHERE id = @id", ids[0]));
    }
}
