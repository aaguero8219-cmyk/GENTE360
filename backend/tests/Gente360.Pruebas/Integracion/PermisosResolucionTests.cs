using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Bandeja y resolucion de permisos: autoridad jerarquica, separacion de deberes y efecto en antiguedad.</summary>
public class PermisosResolucionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private sealed record Item(long Id);
    private sealed record Bandeja(List<Item> Items, int Total);
    private sealed record Sol(long Id, string Estado, long? ResueltoPor, string? MotivoResolucion);
    private sealed record Saldo(long TipoPermisoId, decimal Consumido);

    private sealed record Mundo(DatosTenant D, long Inst, long Raiz, long Hijo, long PHijo);

    private async Task<Mundo> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var r = await VacSiembra.Unidad(d, inst, "R", null);
        var h = await VacSiembra.Unidad(d, inst, "H", r);
        var p = await VacSiembra.Persona(d, inst, codigo + "-h", h, conPrograma: false);
        return new Mundo(d, inst, r, h, p);
    }

    private static async Task<long> Tipo(Mundo m, string codigo, bool conGoce, bool afecta)
    {
        await using var db = m.D.Admin();
        var t = new TipoPermiso
        {
            InstitucionId = m.Inst, Nombre = "T" + codigo, Codigo = codigo, ConGoce = conGoce, AfectaAntiguedad = afecta,
            UnidadMedida = UnidadMedidaPermiso.Dias, TopeAnual = 20, Activo = true,
        };
        db.TiposPermiso.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static async Task<long> Solicitud(Mundo m, long persona, long tipo, DateOnly desde, DateOnly hasta, decimal cant)
    {
        await using var db = m.D.Admin();
        var s = new SolicitudPermiso
        {
            InstitucionId = m.Inst, PersonaId = persona, TipoPermisoId = tipo, FechaDesde = desde, FechaHasta = hasta, Cantidad = cant,
            Estado = EstadoSolicitudPermiso.Solicitada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesPermiso.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static async Task<HttpClient> Designado(Mundo m, string correo, long unidad)
    {
        var persona = await VacSiembra.Persona(m.D, m.Inst, correo, null, false);
        await VacSiembra.Aprobador(m.D, m.Inst, unidad, persona);
        var u = await m.D.UsuarioPoblacion(m.Inst, correo + "@a.test", persona);
        return m.D.Cliente(u, m.Inst);
    }

    private static async Task<List<long>> Ids(HttpClient c) =>
        (await c.GetFromJsonAsync<Bandeja>("/permisos/bandeja"))!.Items.Select(i => i.Id).ToList();

    [Fact]
    public async Task Designado_ve_su_pendiente_y_aprueba()
    {
        var m = await Armar("pr-ok");
        var t = await Tipo(m, "CG", true, false);
        var sol = await Solicitud(m, m.PHijo, t, Lun, Vie, 5);
        var c = await Designado(m, "ok", m.Raiz);

        Assert.Contains(sol, await Ids(c));
        var r = await c.PostAprobarAsync($"/permisos/{sol}/aprobar");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<Sol>())!;
        Assert.Equal("Aprobada", dto.Estado);
        Assert.NotNull(dto.ResueltoPor);
        await using var db = m.D.Admin();
        var s = await db.SolicitudesPermiso.SingleAsync(x => x.Id == sol);
        Assert.Equal(EstadoSolicitudPermiso.Aprobada, s.Estado);
        Assert.NotNull(s.FechaResolucion);
        Assert.True(await db.Bitacora.AnyAsync(b => b.Accion == "permiso_solicitud_aprobada" && b.EntidadId == sol.ToString()));
        Assert.DoesNotContain(sol, await Ids(c));
        // Tipo con goce: no genera periodo no computable.
        Assert.Null(s.PeriodoNoComputableId);
        Assert.False(await db.PeriodosNoComputables.AnyAsync(p => p.InstitucionId == m.Inst));
        // Resuelta: no se vuelve a resolver.
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAprobarAsync($"/permisos/{sol}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Separacion_de_deberes_la_persona_no_aprueba_la_suya()
    {
        var m = await Armar("pr-sod");
        var t = await Tipo(m, "CG", true, false);
        var sol = await Solicitud(m, m.PHijo, t, Lun, Vie, 5);
        await VacSiembra.Aprobador(m.D, m.Inst, m.Hijo, m.PHijo);
        var c = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "yo@pr-sod.test", m.PHijo), m.Inst);

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAprobarAsync($"/permisos/{sol}/aprobar")).StatusCode);
        await using var db = m.D.Admin();
        Assert.Equal(EstadoSolicitudPermiso.Solicitada, (await db.SolicitudesPermiso.SingleAsync(x => x.Id == sol)).Estado);
    }

    [Fact]
    public async Task Rechazar_exige_motivo_y_libera_el_consumo()
    {
        var m = await Armar("pr-rech");
        var t = await Tipo(m, "CG", true, false);
        var sol = await Solicitud(m, m.PHijo, t, Lun, Vie, 5);
        var c = await Designado(m, "rech", m.Raiz);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/permisos/{sol}/rechazar", new { motivo = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/permisos/{sol}/rechazar", new { motivo = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/permisos/{sol}/rechazar", new { motivo = new string('x', 1001) })).StatusCode);

        var rh = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "rh@pr-rech.test", null,
            ("personas", "ver"), ("personas", "ver.todas")), m.Inst);
        Assert.Equal(5, (await rh.GetFromJsonAsync<List<Saldo>>($"/personas/{m.PHijo}/permisos/saldos?anio=2027"))!.Single(x => x.TipoPermisoId == t).Consumido);

        var r = await c.PostAsJsonAsync($"/permisos/{sol}/rechazar", new { motivo = "Cierre de periodo" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<Sol>())!;
        Assert.Equal("Rechazada", dto.Estado);
        Assert.Equal("Cierre de periodo", dto.MotivoResolucion);
        Assert.Equal(0, (await rh.GetFromJsonAsync<List<Saldo>>($"/personas/{m.PHijo}/permisos/saldos?anio=2027"))!.Single(x => x.TipoPermisoId == t).Consumido);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAprobarAsync($"/permisos/{sol}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Aprobar_tipo_sin_goce_que_afecta_antiguedad_crea_un_periodo_y_lo_liga()
    {
        var m = await Armar("pr-ant");
        var t = await Tipo(m, "SG", false, true);
        var sol = await Solicitud(m, m.PHijo, t, Lun, Vie, 5);
        var c = await Designado(m, "ant", m.Raiz);

        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarAsync($"/permisos/{sol}/aprobar")).StatusCode);

        await using var db = m.D.Admin();
        var periodos = await db.PeriodosNoComputables.Where(p => p.InstitucionId == m.Inst && p.PersonaId == m.PHijo).ToListAsync();
        var p = Assert.Single(periodos);
        Assert.Equal(TipoPeriodoNoComputable.LicenciaSinGoce, p.Tipo);
        Assert.Equal(Lun, p.Desde);
        Assert.Equal(Vie, p.Hasta);
        Assert.Equal(p.Id, (await db.SolicitudesPermiso.SingleAsync(x => x.Id == sol)).PeriodoNoComputableId);
    }

    [Fact]
    public async Task Cancelar_la_aprobada_elimina_el_periodo_y_libera_el_saldo()
    {
        var m = await Armar("pr-canc");
        var t = await Tipo(m, "SG", false, true);
        var sol = await Solicitud(m, m.PHijo, t, Lun, Vie, 5);
        var aprobador = await Designado(m, "canc", m.Raiz);
        Assert.Equal(HttpStatusCode.OK, (await aprobador.PostAprobarAsync($"/permisos/{sol}/aprobar")).StatusCode);
        var rh = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "rh@pr-canc.test", null,
            ("personas", "ver"), ("expediente", "editar"), ("personas", "ver.todas")), m.Inst);
        Assert.Equal(5, (await rh.GetFromJsonAsync<List<Saldo>>($"/personas/{m.PHijo}/permisos/saldos?anio=2027"))!.Single(x => x.TipoPermisoId == t).Consumido);

        var r = await rh.PostAsync($"/personas/{m.PHijo}/permisos/{sol}/cancelar", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<Sol>())!;
        Assert.Equal("Cancelada", dto.Estado);
        Assert.NotNull(dto.ResueltoPor);

        await using var db = m.D.Admin();
        Assert.False(await db.PeriodosNoComputables.AnyAsync(p => p.InstitucionId == m.Inst && p.PersonaId == m.PHijo));
        var s = await db.SolicitudesPermiso.SingleAsync(x => x.Id == sol);
        Assert.Null(s.PeriodoNoComputableId);
        Assert.NotNull(s.FechaResolucion);
        Assert.Equal(0, (await rh.GetFromJsonAsync<List<Saldo>>($"/personas/{m.PHijo}/permisos/saldos?anio=2027"))!.Single(x => x.TipoPermisoId == t).Consumido);
    }

    [Fact]
    public async Task Aprobador_de_un_descendiente_no_resuelve_las_solicitudes_de_la_unidad_ancestra()
    {
        var m = await Armar("pr-desc");
        var t = await Tipo(m, "CG", true, false);
        var n = await VacSiembra.Unidad(m.D, m.Inst, "N", m.Hijo);
        var pN = await VacSiembra.Persona(m.D, m.Inst, "pr-desc-n", n, false);
        var solN = await Solicitud(m, pN, t, Lun, Vie, 5);
        var solH = await Solicitud(m, m.PHijo, t, new DateOnly(2027, 4, 5), new DateOnly(2027, 4, 9), 5);

        var deN = await Designado(m, "desc-n", n);
        var ids = await Ids(deN);
        Assert.DoesNotContain(solH, ids);
        Assert.Contains(solN, ids); // control positivo
        Assert.Equal(HttpStatusCode.Forbidden, (await deN.PostAprobarAsync($"/permisos/{solH}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deN.PostAsJsonAsync($"/permisos/{solH}/rechazar", new { motivo = "no" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await deN.PostAprobarAsync($"/permisos/{solN}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Sin_designacion_ni_permiso_central_la_bandeja_da_403()
    {
        var m = await Armar("pr-nada");
        var t = await Tipo(m, "CG", true, false);
        var sol = await Solicitud(m, m.PHijo, t, Lun, Vie, 5);
        var c = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "n@pr-nada.test", null, ("personas", "ver.todas")), m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/permisos/bandeja")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAprobarAsync($"/permisos/{sol}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Respaldo_central_con_alcance_ve_y_aprueba()
    {
        var m = await Armar("pr-cent");
        var t = await Tipo(m, "CG", true, false);
        var sol = await Solicitud(m, m.PHijo, t, Lun, Vie, 5);
        var c = m.D.Cliente(await m.D.UsuarioPoblacion(m.Inst, "c@pr-cent.test", null,
            ("permisos", "aprobar"), ("personas", "ver.todas")), m.Inst);
        Assert.Contains(sol, await Ids(c));
        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarAsync($"/permisos/{sol}/aprobar")).StatusCode);
    }

    // Inc 22: step-up en el aprobar de permisos.
    [Fact]
    public async Task StepUp_aprobar_sin_cabeceras_400_y_con_clave_correcta_aprueba()
    {
        var m = await Armar("pr-su");
        var t = await Tipo(m, "CG", true, false);
        var sol = await Solicitud(m, m.PHijo, t, Lun, Vie, 5);
        var c = await Designado(m, "su", m.Raiz);

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/permisos/{sol}/aprobar", null)).StatusCode);
        await using (var db = m.D.Admin())
            Assert.Equal(EstadoSolicitudPermiso.Solicitada, (await db.SolicitudesPermiso.SingleAsync(x => x.Id == sol)).Estado);

        Assert.Equal(HttpStatusCode.OK, (await c.PostAprobarAsync($"/permisos/{sol}/aprobar")).StatusCode);
    }
}
