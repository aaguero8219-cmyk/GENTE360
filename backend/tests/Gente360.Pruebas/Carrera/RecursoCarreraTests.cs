using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Infraestructura.Carrera;
using Feriado = Gente360.Dominio.Vacaciones.Feriado;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>
/// Inc 27 Task 23: recursos de impugnacion contra una solicitud denegada. Plazo = 3 dias habiles (feriados de la institucion) desde la notificacion;
/// fuera de plazo se registra como extemporaneo y no puede acogerse. Un recurso acogido consolida con el rige de la resolucion impugnada (derivado del recibo).
/// </summary>
public class RecursoCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly ResolucionCarreraTests _base = new(pg);

    private async Task<ResolucionCarreraTests.Mundo> Denegada(string sufijo, DateTimeOffset? resolucion = null, DateTimeOffset? recibo = null)
    {
        var m = await _base.Armar("rec" + sufijo);
        var r = await m.D.Cliente(m.UsuarioResolutor, m.Inst).PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/denegar", new { motivo = "No cumple el requisito de afinidad." });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = m.D.Admin();
        await db.Solicitudes.Where(s => s.Id == m.SolicitudId)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.FechaResolucion, resolucion ?? DateTimeOffset.UtcNow).SetProperty(s => s.FechaRecibo, recibo ?? DateTimeOffset.UtcNow));
        return m;
    }

    private static Task<HttpResponseMessage> Presentar(ResolucionCarreraTests.Mundo m) =>
        m.D.Cliente(m.UsuarioSolicitante, m.Inst).PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/recurso", new { tipo = "Revocatoria", motivo = "El curso si es afin al puesto." });

    private static async Task<long> OtroResolutor(ResolucionCarreraTests.Mundo m, string correo) =>
        await m.D.Usuario(m.Inst, correo, false, ("personas", "ver"), ("personas", "ver.todas"), ("carrera", "resolver"));

    [Fact]
    public async Task Recurso_posterior_a_3_dias_habiles_es_extemporaneo()
    {
        var tarde = await Denegada("tarde", DateTimeOffset.UtcNow.AddDays(-14));
        var r = await Presentar(tarde);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("extemporaneo").GetBoolean());
        await using (var db = tarde.D.Admin())
            Assert.True((await db.RecursosCarrera.AsNoTracking().SingleAsync(x => x.InstitucionId == tarde.Inst)).Extemporaneo); // se registra, marcado
        // Un recurso extemporaneo no puede acogerse.
        var id = json.GetProperty("id").GetInt64();
        var res2 = await OtroResolutor(tarde, "o-tarde@rec.test");
        var acoger = await tarde.D.Cliente(res2, tarde.Inst).PostAprobarJsonAsync($"/carrera/recursos/{id}/resolver", new { resultado = "Acogido", fundamento = "x" });
        Assert.Equal(HttpStatusCode.Conflict, acoger.StatusCode);

        var enTiempo = await Denegada("tiempo");
        var ok = await Presentar(enTiempo);
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.False((await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("extemporaneo").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Presentar(enTiempo)).StatusCode); // una sola impugnacion por resolucion
    }

    [Fact]
    public async Task Computo_de_plazo_usa_calendario_habil_con_feriados()
    {
        var viernes = new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);
        var sinFeriado = await Denegada("hab1", viernes);
        var a = await (await Presentar(sinFeriado)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("2026-12-09", a.GetProperty("plazo").GetString()); // lun, mar, mie

        var conFeriado = await Denegada("hab2", viernes);
        await using (var db = conFeriado.D.Admin())
        {
            db.Feriados.Add(new Feriado { InstitucionId = conFeriado.Inst, Fecha = new(2026, 12, 7), Nombre = "Feriado de prueba" });
            await db.SaveChangesAsync();
        }
        var b = await (await Presentar(conFeriado)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("2026-12-10", b.GetProperty("plazo").GetString()); // el lunes es feriado
    }

    [Fact]
    public async Task Recurso_acogido_genera_reconocimiento_con_el_rige_de_la_resolucion()
    {
        // Recibo en marzo -> el rige del ajuste es el 1 de julio de 2026 (no la fecha del recurso).
        var m = await Denegada("acoge", recibo: new DateTimeOffset(2026, 3, 10, 18, 0, 0, TimeSpan.Zero));
        var pr = await Presentar(m);
        Assert.Equal(HttpStatusCode.Created, pr.StatusCode);
        var id = (await pr.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var url = $"/carrera/recursos/{id}/resolver";
        var juicios = new[] { new { tipo = "GradoAcademico", id = m.Grado, afin = (bool?)true, fundamento = "Afin." }, new { tipo = "Capacitacion", id = m.Curso, afin = (bool?)true, fundamento = "Afin." } };
        var cuerpo = new { resultado = "Acogido", fundamento = "Se acoge: el atestado es afin.", juicios };

        // Separacion de funciones: quien denego (resolutor original) no resuelve el recurso; ni el propio solicitante.
        Assert.Equal(HttpStatusCode.Forbidden, (await m.D.Cliente(m.UsuarioResolutor, m.Inst).PostAprobarJsonAsync(url, cuerpo)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.D.Cliente(m.UsuarioSolicitante, m.Inst).PostAprobarJsonAsync(url, cuerpo)).StatusCode);
        var res2 = await OtroResolutor(m, "o-acoge@rec.test");
        Assert.Equal(HttpStatusCode.BadRequest, (await m.D.Cliente(res2, m.Inst).PostAsJsonAsync(url, cuerpo)).StatusCode); // sin step-up

        var ok = await m.D.Cliente(res2, m.Inst).PostAprobarJsonAsync(url, cuerpo);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        await using var db = m.D.Admin();
        var sol = await db.Solicitudes.AsNoTracking().SingleAsync(x => x.Id == m.SolicitudId);
        Assert.Equal(EstadoSolicitud.Resuelta, sol.Estado);
        var recs = await db.Reconocimientos.AsNoTracking().Where(x => x.InstitucionId == m.Inst && x.SolicitudId == m.SolicitudId).ToListAsync();
        Assert.NotEmpty(recs);
        Assert.All(recs, r => Assert.Equal(new DateOnly(2026, 7, 1), r.Rige));
        var novedades = await db.Novedades.AsNoTracking().Where(x => x.InstitucionId == m.Inst).ToListAsync();
        Assert.Equal(recs.Count(r => r.Puntos > 0m), novedades.Count);
        Assert.All(novedades, n => Assert.Equal(n.Puntos * 2273m, n.Valor)); // Valor = MONTO
        Assert.Equal(ResultadoRecurso.Acogido, (await db.RecursosCarrera.AsNoTracking().SingleAsync(x => x.Id == id)).Resultado);
        // Ya resuelto: no se vuelve a resolver.
        var res3 = await OtroResolutor(m, "o3-acoge@rec.test");
        Assert.Equal(HttpStatusCode.Conflict, (await m.D.Cliente(res3, m.Inst).PostAprobarJsonAsync(url, cuerpo)).StatusCode);
    }

    [Fact]
    public async Task Recurso_rechazado_deja_la_solicitud_denegada_y_solo_el_solicitante_presenta()
    {
        var m = await Denegada("rechaza");
        var ajeno = await m.D.Usuario(m.Inst, "ajeno-rechaza@rec.test", false, ("personas", "ver"), ("carrera", "resolver"));
        Assert.Equal(HttpStatusCode.NotFound, (await m.D.Cliente(ajeno, m.Inst).PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/recurso", new { tipo = "Revocatoria", motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.D.Cliente(m.UsuarioSolicitante, m.Inst).PostAsJsonAsync($"/carrera/solicitudes/{m.SolicitudId}/recurso", new { tipo = "Otro", motivo = "x" })).StatusCode);
        var id = (await (await Presentar(m)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var res2 = await OtroResolutor(m, "o-rechaza@rec.test");
        var r = await m.D.Cliente(res2, m.Inst).PostAsJsonAsync($"/carrera/recursos/{id}/resolver", new { resultado = "Rechazado", fundamento = "Se mantiene la denegatoria." });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = m.D.Admin();
        Assert.Equal(EstadoSolicitud.Denegada, (await db.Solicitudes.AsNoTracking().SingleAsync(x => x.Id == m.SolicitudId)).Estado);
        Assert.Equal(0, await db.Reconocimientos.CountAsync(x => x.InstitucionId == m.Inst));
    }

    [Fact]
    public async Task Recursos_no_se_fugan_entre_instituciones()
    {
        var a = await Denegada("fuga-a");
        var b = await Denegada("fuga-b");
        Assert.Equal(HttpStatusCode.Created, (await Presentar(a)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Presentar(b)).StatusCode);
        await using var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a.Inst });
        var filas = await dbA.RecursosCarrera.AsNoTracking().ToListAsync();
        Assert.NotEmpty(filas);
        Assert.All(filas, f => Assert.Equal(a.Inst, f.InstitucionId));
        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b.Inst });
        Assert.All(await dbB.RecursosCarrera.AsNoTracking().ToListAsync(), f => Assert.Equal(b.Inst, f.InstitucionId));
    }

    [Fact]
    public async Task Fallo_o_cancelacion_en_la_consolidacion_del_recurso_no_deja_acogido_sin_reconocimiento()
    {
        var m = await Denegada("atom", recibo: new DateTimeOffset(2026, 3, 10, 18, 0, 0, TimeSpan.Zero));
        var id = (await (await Presentar(m)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        long reglaId;
        await using (var adm = m.D.Admin()) reglaId = await adm.ReglasCarrera.Where(r => r.InstitucionId == m.Inst).Select(r => r.Id).FirstAsync();
        var plan = new PlanResolucion(m.SolicitudId, m.PersonaId, 2273m, 1m,
            [new LineaPlan("GradoAcademico", m.Grado, "Maestria", 10m, reglaId, "Norma", new(2026, 7, 1), new(2031, 6, 30), null, 0m, 0m, 0m)]);

        // El gancho reclama el recurso y escribe el plan DENTRO de la transaccion y luego falla (lanza / se cancela): TODO se revierte.
        foreach (var cancelar in new[] { false, true })
        {
            await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = m.Inst }))
            {
                var svc = new ResolucionCarrera(db, null!, null!);
                using var cts = new CancellationTokenSource();
                await Assert.ThrowsAnyAsync<Exception>(() => svc.ConsolidarAsync(m.Inst, m.SolicitudId, [EstadoSolicitud.Denegada], m.UsuarioResolutor, null, null, "stepup", cts.Token, async token =>
                {
                    await db.RecursosCarrera.Where(x => x.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Resultado, ResultadoRecurso.Acogido), token);
                    await svc.GuardarPlanEnTransaccionAsync(plan, token);
                    if (cancelar) { cts.Cancel(); token.ThrowIfCancellationRequested(); }
                    throw new InvalidOperationException("caida simulada");
                }));
            }
            await using var chk = m.D.Admin();
            Assert.Equal(EstadoSolicitud.Denegada, (await chk.Solicitudes.AsNoTracking().SingleAsync(x => x.Id == m.SolicitudId)).Estado);
            Assert.Null((await chk.RecursosCarrera.AsNoTracking().SingleAsync(x => x.Id == id)).Resultado);
            Assert.Equal(0, await chk.Reconocimientos.CountAsync(x => x.InstitucionId == m.Inst));
            Assert.Equal(0, await chk.LineasResolucionCarrera.CountAsync(x => x.InstitucionId == m.Inst && x.SolicitudId == m.SolicitudId));
        }

        // Recuperable: el recurso sigue pendiente y un reintento normal lo acoge.
        var res2 = await OtroResolutor(m, "o-atom@rec.test");
        var juicios = new[] { new { tipo = "GradoAcademico", id = m.Grado, afin = (bool?)true, fundamento = "Afin." }, new { tipo = "Capacitacion", id = m.Curso, afin = (bool?)true, fundamento = "Afin." } };
        var ok = await m.D.Cliente(res2, m.Inst).PostAprobarJsonAsync($"/carrera/recursos/{id}/resolver", new { resultado = "Acogido", fundamento = "Se acoge.", juicios });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        await using var fin = m.D.Admin();
        Assert.Equal(ResultadoRecurso.Acogido, (await fin.RecursosCarrera.AsNoTracking().SingleAsync(x => x.Id == id)).Resultado);
        Assert.NotEqual(0, await fin.Reconocimientos.CountAsync(x => x.InstitucionId == m.Inst));
    }

    [Fact]
    public async Task Escribir_recursos_de_otra_institucion_viola_RLS()
    {
        var a = await Denegada("rls-a");
        var b = await Denegada("rls-b");
        var idB = (await (await Presentar(b)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        // INSERT bajo el contexto de A con institucion_id de B: la politica lo rechaza.
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a.Inst }))
        {
            dbA.RecursosCarrera.Add(new RecursoCarrera { InstitucionId = b.Inst, SolicitudId = b.SolicitudId, Tipo = TipoRecurso.Revocatoria, Fecha = new(2026, 12, 1), Plazo = new(2026, 12, 4), Motivo = "x" });
            await Assert.ThrowsAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        }
        // UPDATE bajo el contexto de A sobre la fila de B: no afecta nada (la fila es invisible).
        await using (var dbA2 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a.Inst }))
            Assert.Equal(0, await dbA2.RecursosCarrera.Where(x => x.Id == idB).ExecuteUpdateAsync(u => u.SetProperty(x => x.Motivo, "hack")));
        await using var adm = b.D.Admin();
        Assert.Equal("El curso si es afin al puesto.", (await adm.RecursosCarrera.AsNoTracking().SingleAsync(x => x.Id == idB)).Motivo);
    }
}
