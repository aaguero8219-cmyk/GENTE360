using System.Net;
using System.Net.Http.Json;
using Gente360.Api.Endpoints;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Vacaciones;
using Microsoft.EntityFrameworkCore;
using Col = Gente360.Api.Endpoints.VacacionesColectivasEndpoints;

namespace Gente360.Pruebas.Integracion;

/// <summary>Proceso colectivo de la UTH: genera (Borrador), solicita (boletas FIFO con negativo permitido), aprueba/rechaza en bloque; separacion de deberes.</summary>
public class VacacionesColectivasTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    // 2027-03-01 es lunes.
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private sealed record Entorno(DatosTenant D, long Inst, long PGen, long PJefa, long UGen, long UJefa, HttpClient Gen, HttpClient Jefa);

    private async Task<Entorno> Nuevo(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var pGen = await VacSiembra.Persona(d, inst, codigo + "-gen", null);
        var pJefa = await VacSiembra.Persona(d, inst, codigo + "-jefa", null);
        var uGen = await d.UsuarioPoblacion(inst, "uth@" + codigo + ".test", pGen,
            ("vacaciones", "colectiva.generar"), ("personas", "ver.todas"), ("expediente", "ver"));
        var uJefa = await d.UsuarioPoblacion(inst, "jefa@" + codigo + ".test", pJefa,
            ("vacaciones", "colectiva.aprobar"), ("personas", "ver.todas"), ("expediente", "ver"));
        return new(d, inst, pGen, pJefa, uGen, uJefa, d.Cliente(uGen, inst), d.Cliente(uJefa, inst));
    }

    private static Col.ColectivaAlta Alta(string nombre, IEnumerable<long> personas, params (DateOnly, DateOnly)[] tramos) =>
        new(nombre, (tramos.Length == 0 ? [(Lun, Vie)] : tramos).Select(t => new Col.TramoAlta(t.Item1, t.Item2)).ToList(), personas.ToList());

    private static async Task<long> Generar(Entorno e, string nombre, IEnumerable<long> personas, params (DateOnly, DateOnly)[] tramos)
    {
        var r = await e.Gen.PostAsJsonAsync("/vacaciones/colectivas", Alta(nombre, personas, tramos));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Col.ColectivaDto>())!.Id;
    }

    private static async Task<Col.ResultadoSolicitud> Solicitar(Entorno e, long id)
    {
        var r = await e.Gen.PostAsync($"/vacaciones/colectivas/{id}/solicitar", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Col.ResultadoSolicitud>())!;
    }

    private static Task<VacSiembra.SaldoDto> Saldo(Entorno e, long persona, string fecha = "2027-03-01") =>
        e.Gen.GetFromJsonAsync<VacSiembra.SaldoDto>($"/personas/{persona}/vacaciones/saldo?fecha={fecha}")!;

    [Fact]
    public async Task Genera_una_boleta_por_funcionario_mismas_fechas()
    {
        var e = await Nuevo("vc-ok");
        await VacSiembra.Feriado(e.D, e.Inst, new DateOnly(2027, 3, 3));
        var f1 = await VacSiembra.Persona(e.D, e.Inst, "vc-ok-1", null);
        var f2 = await VacSiembra.Persona(e.D, e.Inst, "vc-ok-2", null);
        var antes = (await Saldo(e, f1)).TotalDisponible;
        var id = await Generar(e, "Cierre de fin de a\u00f1o", [f1, f2]);

        var res = await Solicitar(e, id);

        Assert.Equal("Solicitado", res.Estado);
        Assert.Equal(2, res.Generadas.Count);
        Assert.Empty(res.Excluidos);
        Assert.All(res.Generadas, b => { Assert.Equal(Lun, b.FechaDesde); Assert.Equal(Vie, b.FechaHasta); Assert.Equal(4m, b.DiasHabiles); Assert.Equal("Solicitada", b.Estado); });
        Assert.Equal(new[] { f1, f2 }.OrderBy(x => x), res.Generadas.Select(b => b.PersonaId).OrderBy(x => x));
        await using var db = e.D.Admin();
        var boletas = await db.SolicitudesVacaciones.Where(s => s.ProcesoColectivoId == id).ToListAsync();
        Assert.Equal(2, boletas.Count);
        Assert.All(boletas, s => { Assert.Equal(TipoBoleta.Madre, s.Tipo); Assert.Equal(e.UGen, s.SolicitadoPor); });
        var movs = await db.MovimientosVacaciones.Where(m => boletas.Select(b => b.Id).Contains(m.SolicitudId)).ToListAsync();
        Assert.All(movs, m => { Assert.Equal(TipoMovimiento.Consumo, m.Tipo); Assert.False(m.Anulado); });
        Assert.Equal(8m, movs.Sum(m => m.Dias));
        Assert.Equal(antes - 4m, (await Saldo(e, f1)).TotalDisponible);
        Assert.Equal(EstadoProcesoColectivo.Solicitado, (await db.ProcesosColectivosVacaciones.SingleAsync(p => p.Id == id)).Estado);
        var det = (await e.Gen.GetFromJsonAsync<Col.ColectivaDto>($"/vacaciones/colectivas/{id}"))!;
        Assert.Equal(2, det.Boletas.Count);
        Assert.Equal(2, det.PersonaIds.Count);
    }

    [Fact]
    public async Task Sin_saldo_queda_negativo_contra_periodo_en_curso()
    {
        var e = await Nuevo("vc-neg");
        // Ingreso reciente: al 2027-03-01 lleva 3 meses de servicio (2.5 dias devengados) y la agenda pide 5.
        var nuevo = await VacSiembra.Persona(e.D, e.Inst, "vc-neg-1", null, baseAntiguedad: new DateOnly(2026, 12, 1));
        var antes = await Saldo(e, nuevo);
        Assert.True(antes.TotalDisponible < 5m);
        var id = await Generar(e, "Cierre", [nuevo]);

        var res = await Solicitar(e, id);

        Assert.Single(res.Generadas);
        Assert.Empty(res.Excluidos);
        var saldo = await Saldo(e, nuevo);
        Assert.Equal(antes.TotalDisponible - 5m, saldo.TotalDisponible);
        Assert.True(saldo.TotalDisponible < 0m);
        var enCurso = saldo.Periodos.Last(); // el periodo mas reciente es el que esta en curso
        Assert.True(enCurso.Disponible < 0m);
        Assert.Equal(5m, saldo.Periodos.Sum(p => p.Consumido));
    }

    [Fact]
    public async Task Programa_sin_tramos_carga_todo_al_periodo_en_curso_sin_lanzar()
    {
        var e = await Nuevo("vc-sint");
        long persona;
        await using (var db = e.D.Admin())
        {
            var prog = new ProgramaVacaciones { InstitucionId = e.Inst, Nombre = "sin-tramos" };
            db.ProgramasVacaciones.Add(prog);
            await db.SaveChangesAsync();
            persona = await VacSiembra.Persona(e.D, e.Inst, "vc-sint-1", null, conPrograma: false);
            (await db.Personas.SingleAsync(p => p.Id == persona)).ProgramaVacacionesId = prog.Id;
            await db.SaveChangesAsync();
        }
        var id = await Generar(e, "Cierre", [persona]);

        var res = await Solicitar(e, id);

        Assert.Single(res.Generadas);
        var saldo = await Saldo(e, persona);
        Assert.Single(saldo.Periodos);
        Assert.Equal(-5m, saldo.Periodos[0].Disponible);
    }

    [Fact]
    public async Task Excluye_y_reporta_sin_programa_inactivo_solape()
    {
        var e = await Nuevo("vc-exc");
        var ok = await VacSiembra.Persona(e.D, e.Inst, "vc-exc-ok", null);
        var sinProg = await VacSiembra.Persona(e.D, e.Inst, "vc-exc-sp", null, conPrograma: false);
        var inactivo = await VacSiembra.Persona(e.D, e.Inst, "vc-exc-in", null);
        var solapa = await VacSiembra.Persona(e.D, e.Inst, "vc-exc-so", null);
        await using (var db = e.D.Admin())
        {
            (await db.Personas.SingleAsync(p => p.Id == inactivo)).Estado = EstadoPersona.Pasivo;
            await db.SaveChangesAsync();
        }
        await VacSiembra.Solicitud(e.D, e.Inst, solapa, Lun, Vie, 5);
        var id = await Generar(e, "Cierre", [ok, sinProg, inactivo, solapa]);

        var res = await Solicitar(e, id);

        Assert.Equal([ok], res.Generadas.Select(b => b.PersonaId));
        Assert.Equal(3, res.Excluidos.Count);
        Assert.Contains("programa", res.Excluidos.Single(x => x.PersonaId == sinProg).Motivo);
        Assert.Contains("activa", res.Excluidos.Single(x => x.PersonaId == inactivo).Motivo);
        Assert.Contains("traslapa", res.Excluidos.Single(x => x.PersonaId == solapa).Motivo);
        await using var db2 = e.D.Admin();
        Assert.Equal([ok], await db2.SolicitudesVacaciones.Where(s => s.ProcesoColectivoId == id).Select(s => s.PersonaId).ToListAsync());
        var det = (await e.Gen.GetFromJsonAsync<Col.ColectivaDto>($"/vacaciones/colectivas/{id}"))!;
        Assert.Equal(3, det.Excluidos.Count);
    }

    [Fact]
    public async Task Fechas_sin_dias_habiles_excluye_a_todos_y_el_proceso_sigue_en_borrador()
    {
        var e = await Nuevo("vc-cero");
        var f = await VacSiembra.Persona(e.D, e.Inst, "vc-cero-1", null);
        var id = await Generar(e, "Fin de semana", [f], (new DateOnly(2027, 3, 6), new DateOnly(2027, 3, 7))); // sabado y domingo

        var res = await Solicitar(e, id);

        Assert.Empty(res.Generadas);
        Assert.Equal("Borrador", res.Estado);
        Assert.Contains("h\u00e1biles", res.Excluidos.Single().Motivo);
        await using var db = e.D.Admin();
        Assert.Equal(EstadoProcesoColectivo.Borrador, (await db.ProcesosColectivosVacaciones.SingleAsync(p => p.Id == id)).Estado);
    }

    [Fact]
    public async Task Generador_no_puede_incluirse_en_el_proceso()
    {
        var e = await Nuevo("vc-sodg");
        var f = await VacSiembra.Persona(e.D, e.Inst, "vc-sodg-1", null);

        var r = await e.Gen.PostAsJsonAsync("/vacaciones/colectivas", Alta("x", [f, e.PGen]));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        await using var db = e.D.Admin();
        Assert.Empty(await db.ProcesosColectivosVacaciones.Where(p => p.InstitucionId == e.Inst).ToListAsync());
    }

    [Fact]
    public async Task Jefa_no_aprueba_proceso_que_la_incluye_ni_el_generador_el_suyo()
    {
        var e = await Nuevo("vc-sodj");
        var f = await VacSiembra.Persona(e.D, e.Inst, "vc-sodj-1", null);
        var id = await Generar(e, "Incluye a la jefa", [f, e.PJefa]);
        await Solicitar(e, id);

        var r = await e.Jefa.PostAprobarAsync($"/vacaciones/colectivas/{id}/aprobar");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        await using var db = e.D.Admin();
        Assert.Equal(EstadoProcesoColectivo.Solicitado, (await db.ProcesosColectivosVacaciones.SingleAsync(p => p.Id == id)).Estado);
        Assert.All(await db.SolicitudesVacaciones.Where(s => s.ProcesoColectivoId == id).ToListAsync(), s => Assert.Equal(EstadoSolicitud.Solicitada, s.Estado));

        // el generador con permiso de aprobar tampoco aprueba el suyo
        var ambos = await e.D.UsuarioPoblacion(e.Inst, "ambos@vc-sodj.test", null, ("vacaciones", "colectiva.generar"), ("vacaciones", "colectiva.aprobar"), ("personas", "ver.todas"));
        var c = e.D.Cliente(ambos, e.Inst);
        var f2 = await VacSiembra.Persona(e.D, e.Inst, "vc-sodj-2", null);
        var id2 = (await (await c.PostAsJsonAsync("/vacaciones/colectivas", Alta("propio", [f2]))).Content.ReadFromJsonAsync<Col.ColectivaDto>())!.Id;
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync($"/vacaciones/colectivas/{id2}/solicitar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAprobarAsync($"/vacaciones/colectivas/{id2}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Aprobar_en_bloque_firma_todas_y_las_boletas_no_se_resuelven_una_a_una()
    {
        var e = await Nuevo("vc-apr");
        var f1 = await VacSiembra.Persona(e.D, e.Inst, "vc-apr-1", null);
        var f2 = await VacSiembra.Persona(e.D, e.Inst, "vc-apr-2", null);
        var id = await Generar(e, "Cierre", [f1, f2]);
        var res = await Solicitar(e, id);

        // por la via individual no se puede
        var central = e.D.Cliente(await e.D.UsuarioPoblacion(e.Inst, "c@vc-apr.test", null, ("vacaciones", "aprobar"), ("personas", "ver.todas"), ("expediente", "ver")), e.Inst);
        Assert.Equal(HttpStatusCode.Conflict, (await central.PostAprobarAsync($"/vacaciones/{res.Generadas[0].Id}/aprobar")).StatusCode);
        var bandeja = (await central.GetFromJsonAsync<VacSiembra.BandejaDto>("/vacaciones/bandeja"))!;
        Assert.DoesNotContain(bandeja.Items, i => res.Generadas.Any(g => g.Id == i.Id));

        var r = await e.Jefa.PostAprobarAsync($"/vacaciones/colectivas/{id}/aprobar");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var det = (await r.Content.ReadFromJsonAsync<Col.ColectivaDto>())!;
        Assert.Equal("Aprobado", det.Estado);
        Assert.Equal(e.UJefa, det.AprobadoPor);
        Assert.All(det.Boletas, b => Assert.Equal("Aprobada", b.Estado));
        await using var db = e.D.Admin();
        Assert.All(await db.SolicitudesVacaciones.Where(s => s.ProcesoColectivoId == id).ToListAsync(),
            s => { Assert.Equal(EstadoSolicitud.Aprobada, s.Estado); Assert.Equal(e.UJefa, s.AprobadoPor); });
        // ya no se puede resolver de nuevo
        Assert.Equal(HttpStatusCode.Conflict, (await e.Jefa.PostAprobarAsync($"/vacaciones/colectivas/{id}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await e.Jefa.PostAsJsonAsync($"/vacaciones/colectivas/{id}/rechazar", new Col.MotivoColectiva("x"))).StatusCode);
    }

    [Fact]
    public async Task Boleta_colectiva_no_se_cancela_individualmente_ni_por_RH_ni_por_me()
    {
        var e = await Nuevo("vc-can");
        var f = await VacSiembra.Persona(e.D, e.Inst, "vc-can-1", null);
        var id = await Generar(e, "Cierre", [f]);
        var boleta = (await Solicitar(e, id)).Generadas.Single();
        var antes = (await Saldo(e, f)).TotalDisponible;
        var propio = e.D.Cliente(await e.D.UsuarioPoblacion(e.Inst, "f@vc-can.test", f), e.Inst);

        Assert.Equal(HttpStatusCode.Conflict, (await e.Gen.PostAsync($"/vacaciones/{boleta.Id}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await propio.PostAsync($"/me/vacaciones/{boleta.Id}/cancelar", null)).StatusCode);

        Assert.Equal(antes, (await Saldo(e, f)).TotalDisponible);
        await using var db = e.D.Admin();
        Assert.All(await db.MovimientosVacaciones.Where(m => m.SolicitudId == boleta.Id).ToListAsync(), m => Assert.False(m.Anulado));
        Assert.Equal(EstadoSolicitud.Solicitada, (await db.SolicitudesVacaciones.SingleAsync(s => s.Id == boleta.Id)).Estado);
    }

    [Fact]
    public async Task Rechazar_revierte_todas_y_el_saldo_vuelve()
    {
        var e = await Nuevo("vc-rec");
        var f1 = await VacSiembra.Persona(e.D, e.Inst, "vc-rec-1", null);
        var f2 = await VacSiembra.Persona(e.D, e.Inst, "vc-rec-2", null, baseAntiguedad: new DateOnly(2026, 12, 1));
        var a1 = (await Saldo(e, f1)).TotalDisponible;
        var a2 = (await Saldo(e, f2)).TotalDisponible;
        var id = await Generar(e, "Cierre", [f1, f2]);
        await Solicitar(e, id);
        Assert.Equal(a2 - 5m, (await Saldo(e, f2)).TotalDisponible);

        var r = await e.Jefa.PostAsJsonAsync($"/vacaciones/colectivas/{id}/rechazar", new Col.MotivoColectiva("No procede"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Rechazado", (await r.Content.ReadFromJsonAsync<Col.ColectivaDto>())!.Estado);
        Assert.Equal(a1, (await Saldo(e, f1)).TotalDisponible);
        Assert.Equal(a2, (await Saldo(e, f2)).TotalDisponible);
        await using var db = e.D.Admin();
        var boletas = await db.SolicitudesVacaciones.Where(s => s.ProcesoColectivoId == id).ToListAsync();
        Assert.All(boletas, s => Assert.Equal(EstadoSolicitud.Rechazada, s.Estado));
        Assert.All(await db.MovimientosVacaciones.Where(m => boletas.Select(b => b.Id).Contains(m.SolicitudId)).ToListAsync(), m => Assert.True(m.Anulado));
    }

    [Fact]
    public async Task Sin_permiso_403_y_solo_el_generador_solicita_y_validaciones_400()
    {
        var e = await Nuevo("vc-perm");
        var f = await VacSiembra.Persona(e.D, e.Inst, "vc-perm-1", null);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Jefa.PostAsJsonAsync("/vacaciones/colectivas", Alta("x", [f]))).StatusCode);
        var id = await Generar(e, "ok", [f]);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Jefa.PostAsync($"/vacaciones/colectivas/{id}/solicitar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Gen.PostAprobarAsync($"/vacaciones/colectivas/{id}/aprobar")).StatusCode);
        // aprobar un Borrador (aun no solicitado) es una transicion invalida
        Assert.Equal(HttpStatusCode.Conflict, (await e.Jefa.PostAprobarAsync($"/vacaciones/colectivas/{id}/aprobar")).StatusCode);
        // solicitar dos veces
        await Solicitar(e, id);
        Assert.Equal(HttpStatusCode.Conflict, (await e.Gen.PostAsync($"/vacaciones/colectivas/{id}/solicitar", null)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await e.Gen.PostAsJsonAsync("/vacaciones/colectivas", Alta("", [f]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Gen.PostAsJsonAsync("/vacaciones/colectivas", Alta("x", []))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Gen.PostAsJsonAsync("/vacaciones/colectivas", Alta("x", [f], (Vie, Lun)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Gen.PostAsJsonAsync("/vacaciones/colectivas", Alta("x", [f], (Lun, Vie), (Vie, Vie.AddDays(3))))).StatusCode); // tramos traslapados
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Gen.PostAsJsonAsync("/vacaciones/colectivas", Alta("x", [999999999L]))).StatusCode); // persona inexistente
        Assert.Equal(HttpStatusCode.NotFound, (await e.Gen.GetAsync("/vacaciones/colectivas/999999999")).StatusCode);
        var lista = (await e.Jefa.GetFromJsonAsync<List<System.Text.Json.JsonElement>>("/vacaciones/colectivas"))!;
        Assert.Single(lista);
    }

    // Inc 22: step-up en el aprobar en bloque de la colectiva.
    [Fact]
    public async Task StepUp_aprobar_sin_cabeceras_400_y_con_clave_correcta_aprueba()
    {
        var e = await Nuevo("vc-su");
        var f1 = await VacSiembra.Persona(e.D, e.Inst, "vc-su-1", null);
        var id = await Generar(e, "Cierre", [f1]);
        await Solicitar(e, id);

        Assert.Equal(HttpStatusCode.BadRequest, (await e.Jefa.PostAsync($"/vacaciones/colectivas/{id}/aprobar", null)).StatusCode);
        await using (var db = e.D.Admin())
            Assert.Equal(EstadoProcesoColectivo.Solicitado, (await db.ProcesosColectivosVacaciones.SingleAsync(p => p.Id == id)).Estado);

        var r = await e.Jefa.PostAprobarAsync($"/vacaciones/colectivas/{id}/aprobar");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Aprobado", (await r.Content.ReadFromJsonAsync<Col.ColectivaDto>())!.Estado);
    }
}
