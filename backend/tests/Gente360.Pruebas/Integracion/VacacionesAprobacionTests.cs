using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Vacaciones;
using Microsoft.EntityFrameworkCore;
using static Gente360.Pruebas.Integracion.VacSiembra;

namespace Gente360.Pruebas.Integracion;

/// <summary>Aprobacion jerarquica: aprobador designado (unidad o ancestros) o respaldo central, con separacion de deberes.</summary>
public class VacacionesAprobacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private sealed record Mundo(DatosTenant D, long Inst, long Raiz, long Hijo, long Hermana, long PHijo, long Solicitud);

    // R -> H, R -> S (hermana de H). pHijo en H con solicitud de 5 dias.
    private async Task<Mundo> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var r = await VacSiembra.Unidad(d, inst, "R", null);
        var h = await VacSiembra.Unidad(d, inst, "H", r);
        var s = await VacSiembra.Unidad(d, inst, "S", r);
        var pHijo = await VacSiembra.Persona(d, inst, codigo + "-h", h);
        var sol = await VacSiembra.Solicitud(d, inst, pHijo, Lun, Vie, 5);
        return new Mundo(d, inst, r, h, s, pHijo, sol);
    }

    private static async Task<HttpClient> Designado(Mundo m, string correo, long unidad)
    {
        var persona = await VacSiembra.Persona(m.D, m.Inst, correo, null, false);
        await VacSiembra.Aprobador(m.D, m.Inst, unidad, persona);
        var u = await m.D.UsuarioPoblacion(m.Inst, correo + "@a.test", persona);
        return m.D.Cliente(u, m.Inst);
    }

    private static async Task<List<long>> IdsBandeja(HttpClient c) =>
        (await c.GetFromJsonAsync<BandejaDto>("/vacaciones/bandeja"))!.Items.Select(i => i.Id).ToList();

    [Fact]
    public async Task Aprobador_designado_en_ancestro_aprueba_y_la_ve_en_su_bandeja()
    {
        var m = await Armar("va-anc");
        var c = await Designado(m, "anc", m.Raiz);

        Assert.Contains(m.Solicitud, await IdsBandeja(c));
        var r = await c.PostAprobarAsync($"/vacaciones/{m.Solicitud}/aprobar");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = m.D.Admin();
        var s = await db.SolicitudesVacaciones.SingleAsync(x => x.Id == m.Solicitud);
        Assert.Equal(EstadoSolicitud.Aprobada, s.Estado);
        Assert.NotNull(s.AprobadoPor);
        Assert.NotNull(s.FechaResolucion);
        Assert.True(await db.Bitacora.AnyAsync(b => b.Accion == "vacaciones_solicitud_aprobada" && b.EntidadId == m.Solicitud.ToString()));
        Assert.DoesNotContain(m.Solicitud, await IdsBandeja(c)); // ya no esta Solicitada
    }

    [Fact]
    public async Task Aprobador_designado_en_la_propia_unidad_aprueba()
    {
        var m = await Armar("va-prop");
        var c = await Designado(m, "prop", m.Hijo);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarAsync($"/vacaciones/{m.Solicitud}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Aprobador_de_unidad_hermana_no_puede_ni_la_ve()
    {
        var m = await Armar("va-herm");
        var herm = await Designado(m, "herm", m.Hermana);

        Assert.DoesNotContain(m.Solicitud, await IdsBandeja(herm));
        Assert.Equal(HttpStatusCode.Forbidden, (await herm.PostAprobarAsync($"/vacaciones/{m.Solicitud}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await herm.PostAsJsonAsync($"/vacaciones/{m.Solicitud}/rechazar", new MotivoDto("no"))).StatusCode);
    }

    // Direccion descendiente: un aprobador de un DESCENDIENTE (N bajo H) no aprueba ni ve lo de H ni de R;
    // un aprobador de H si aprueba y ve lo de N (control positivo).
    [Fact]
    public async Task Aprobador_de_un_descendiente_no_aprueba_ni_ve_las_solicitudes_de_la_unidad_ancestra()
    {
        var m = await Armar("va-desc");
        var n = await VacSiembra.Unidad(m.D, m.Inst, "N", m.Hijo);
        var pN = await VacSiembra.Persona(m.D, m.Inst, "va-desc-n", n);
        var solN = await VacSiembra.Solicitud(m.D, m.Inst, pN, Lun, Vie, 5);
        var pR = await VacSiembra.Persona(m.D, m.Inst, "va-desc-r", m.Raiz);
        var solR = await VacSiembra.Solicitud(m.D, m.Inst, pR, Lun, Vie, 5);

        var deN = await Designado(m, "desc-n", n);
        var ids = await IdsBandeja(deN);
        Assert.DoesNotContain(m.Solicitud, ids); // persona en H (ancestro de N)
        Assert.DoesNotContain(solR, ids);        // persona en R
        Assert.Contains(solN, ids);              // control positivo: su propia unidad
        Assert.Equal(HttpStatusCode.Forbidden, (await deN.PostAprobarAsync($"/vacaciones/{m.Solicitud}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deN.PostAprobarAsync($"/vacaciones/{solR}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await deN.PostAprobarAsync($"/vacaciones/{solN}/aprobar")).StatusCode);

        // Aprobador de H: ve y aprueba lo de H y lo de su descendiente N (si no estuviera resuelta), pero no lo de R.
        var solN2 = await VacSiembra.Solicitud(m.D, m.Inst, pN, new DateOnly(2027, 4, 5), new DateOnly(2027, 4, 9), 5);
        var deH = await Designado(m, "desc-h", m.Hijo);
        var idsH = await IdsBandeja(deH);
        Assert.Contains(solN2, idsH);
        Assert.Contains(m.Solicitud, idsH);
        Assert.DoesNotContain(solR, idsH);
        Assert.Equal(HttpStatusCode.Forbidden, (await deH.PostAprobarAsync($"/vacaciones/{solR}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await deH.PostAprobarAsync($"/vacaciones/{solN2}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Usuario_sin_designacion_ni_permiso_no_entra_a_la_bandeja_ni_aprueba()
    {
        var m = await Armar("va-nada");
        var u = await m.D.UsuarioPoblacion(m.Inst, "nada@va-nada.test", null, ("personas", "ver.todas"));
        var c = m.D.Cliente(u, m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/vacaciones/bandeja")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAprobarAsync($"/vacaciones/{m.Solicitud}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Respaldo_central_con_alcance_aprueba_y_el_saldo_queda_descontado()
    {
        var m = await Armar("va-cent");
        var u = await m.D.UsuarioPoblacion(m.Inst, "c@va-cent.test", null,
            ("vacaciones", "aprobar"), ("personas", "ver.todas"), ("expediente", "ver"));
        var c = m.D.Cliente(u, m.Inst);

        Assert.Contains(m.Solicitud, await IdsBandeja(c));
        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarAsync($"/vacaciones/{m.Solicitud}/aprobar")).StatusCode);

        var saldo = (await c.GetFromJsonAsync<SaldoDto>($"/personas/{m.PHijo}/vacaciones/saldo"))!;
        Assert.Equal(5, saldo.Reservado);
        Assert.Equal(saldo.Periodos.Sum(p => p.Devengado), saldo.TotalDisponible);
        Assert.Contains(saldo.Solicitudes, x => x.Id == m.Solicitud && x.Estado == "Aprobada");
    }

    [Fact]
    public async Task Respaldo_central_sin_alcance_sobre_la_persona_da_403()
    {
        var m = await Armar("va-cena");
        var u = await m.D.UsuarioPoblacion(m.Inst, "c@va-cena.test", null, ("vacaciones", "aprobar")); // sin ver.todas ni persona
        var c = m.D.Cliente(u, m.Inst);
        Assert.Empty(await IdsBandeja(c));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAprobarAsync($"/vacaciones/{m.Solicitud}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Separacion_de_deberes_la_persona_no_aprueba_la_suya()
    {
        var m = await Armar("va-sep");
        await VacSiembra.Aprobador(m.D, m.Inst, m.Hijo, m.PHijo); // la propia persona es aprobadora de su unidad
        var u = await m.D.UsuarioPoblacion(m.Inst, "yo@va-sep.test", m.PHijo, ("vacaciones", "aprobar"), ("personas", "ver.todas"));
        var c = m.D.Cliente(u, m.Inst);

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAprobarAsync($"/vacaciones/{m.Solicitud}/aprobar")).StatusCode);
        await using var db = m.D.Admin();
        Assert.Equal(EstadoSolicitud.Solicitada, (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == m.Solicitud)).Estado);
    }

    [Fact]
    public async Task Rechazar_exige_motivo_y_lo_guarda()
    {
        var m = await Armar("va-rech");
        var c = await Designado(m, "rech", m.Raiz);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/vacaciones/{m.Solicitud}/rechazar", new MotivoDto(null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/vacaciones/{m.Solicitud}/rechazar", new MotivoDto("  "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/vacaciones/{m.Solicitud}/rechazar", new MotivoDto(new string('x', 1001)))).StatusCode);

        var r = await c.PostAsJsonAsync($"/vacaciones/{m.Solicitud}/rechazar", new MotivoDto("Cierre de periodo"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = m.D.Admin();
        var s = await db.SolicitudesVacaciones.SingleAsync(x => x.Id == m.Solicitud);
        Assert.Equal(EstadoSolicitud.Rechazada, s.Estado);
        Assert.Equal("Cierre de periodo", s.Observacion);
        // una resuelta no se vuelve a resolver
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAprobarAsync($"/vacaciones/{m.Solicitud}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Cancelar_por_el_solicitante_libera_la_reserva()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("va-canc");
        var persona = await VacSiembra.Persona(d, inst, "va-canc", null);
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@va-canc.test", null,
            ("expediente", "ver"), ("expediente", "editar"), ("personas", "ver.todas")), inst);
        var otro = d.Cliente(await d.UsuarioPoblacion(inst, "otro@va-canc.test", null, ("expediente", "ver"), ("personas", "ver.todas")), inst);

        var s = (await (await rh.PostAsJsonAsync($"/personas/{persona}/vacaciones", new AltaDto(Lun, Vie))).Content.ReadFromJsonAsync<SolDto>())!;
        var creada = (await rh.GetFromJsonAsync<SaldoDto>($"/personas/{persona}/vacaciones/saldo"))!;
        Assert.Equal(0, creada.Reservado);
        Assert.Equal(5, creada.Periodos.Sum(p => p.Consumido));

        Assert.Equal(HttpStatusCode.Forbidden, (await otro.PostAsync($"/vacaciones/{s.Id}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rh.PostAsync($"/vacaciones/{s.Id}/cancelar", null)).StatusCode);

        var saldo = (await rh.GetFromJsonAsync<SaldoDto>($"/personas/{persona}/vacaciones/saldo"))!;
        Assert.Equal(0, saldo.Reservado);
        Assert.Contains(saldo.Solicitudes, x => x.Id == s.Id && x.Estado == "Cancelada");
        Assert.Equal(HttpStatusCode.Conflict, (await rh.PostAsync($"/vacaciones/{s.Id}/cancelar", null)).StatusCode);
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var a = await Armar("va-isa");
        var b = await Armar("va-isb");
        var c = await Designado(a, "isa", a.Raiz);

        Assert.DoesNotContain(b.Solicitud, await IdsBandeja(c));
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAprobarAsync($"/vacaciones/{b.Solicitud}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/vacaciones/{b.Solicitud}/rechazar", new MotivoDto("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/vacaciones/{b.Solicitud}/cancelar", null)).StatusCode);
    }
}
