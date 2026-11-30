using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// No-fuga a nivel de endpoint: un actor de la institucion A (con todos los permisos relevantes, designado aprobador
/// y con persona propia) no puede ver ni tocar tipos, solicitudes, saldos ni bandeja de la institucion B. Los ids de B son
/// reales (sembrados en B): la prueba ejerce el cruce de instituciones, no ids inexistentes.
/// </summary>
public class PermisosNoFugaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private sealed record Item(long Id);
    private sealed record Bandeja(List<Item> Items, int Total);
    private sealed record TipoDto(long Id);
    private sealed record SolDto(long Id);
    private sealed record Alta(long? TipoPermisoId, DateOnly? FechaDesde, DateOnly? FechaHasta, DateOnly? Fecha,
        TimeOnly? HoraInicio, TimeOnly? HoraFin, string? Justificacion);

    private sealed record Mundo(DatosTenant D, long InstA, long InstB, HttpClient CA, long PersonaA, long TipoA, long SolA,
        long PersonaB, long TipoB, long SolB, HttpClient CPropioA);

    private static async Task<long> Tipo(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var t = new TipoPermiso
        {
            InstitucionId = inst, Nombre = "T" + codigo, Codigo = codigo, ConGoce = true,
            UnidadMedida = UnidadMedidaPermiso.Dias, TopeAnual = 20, Activo = true,
        };
        db.TiposPermiso.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static async Task<long> Solicitud(DatosTenant d, long inst, long persona, long tipo)
    {
        await using var db = d.Admin();
        var s = new SolicitudPermiso
        {
            InstitucionId = inst, PersonaId = persona, TipoPermisoId = tipo, FechaDesde = Lun, FechaHasta = Vie, Cantidad = 5,
            Estado = EstadoSolicitudPermiso.Solicitada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesPermiso.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private async Task<Mundo> Armar(string sufijo)
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("pnf-a-" + sufijo);
        var b = await d.Institucion("pnf-b-" + sufijo);

        // Institucion B: unidad, persona, tipo y solicitud pendiente reales.
        var uB = await VacSiembra.Unidad(d, b, "UB", null);
        var pB = await VacSiembra.Persona(d, b, "pnf-b-" + sufijo, uB, conPrograma: false);
        var tB = await Tipo(d, b, "TB");
        var sB = await Solicitud(d, b, pB, tB);

        // Institucion A: unidad, persona, tipo, solicitud; actor con todos los permisos y designado aprobador de la unidad.
        var uA = await VacSiembra.Unidad(d, a, "UA", null);
        var pA = await VacSiembra.Persona(d, a, "pnf-a-" + sufijo, uA, conPrograma: false);
        var tA = await Tipo(d, a, "TA");
        var sA = await Solicitud(d, a, pA, tA);
        var actorPersona = await VacSiembra.Persona(d, a, "pnf-a-ap-" + sufijo, null, conPrograma: false);
        await VacSiembra.Aprobador(d, a, uA, actorPersona);
        var actor = await d.UsuarioPoblacion(a, "actor@pnf-a-" + sufijo + ".test", actorPersona,
            ("permisos", "configurar"), ("personas", "ver"), ("personas", "ver.todas"), ("expediente", "editar"));
        var propio = d.Cliente(await d.UsuarioPoblacion(a, "propio@pnf-a-" + sufijo + ".test", pA), a);
        return new Mundo(d, a, b, d.Cliente(actor, a), pA, tA, sA, pB, tB, sB, propio);
    }

    private static Alta AltaDias(long tipo) => new(tipo, Lun, Vie, null, null, null, null);
    // Semana siguiente: no se traslapa con la solicitud sembrada de A, asi el rechazo se debe al tipo ajeno y no a un conflicto de fechas.
    private static Alta AltaOtraSemana(long tipo) => new(tipo, Lun.AddDays(14), Vie.AddDays(14), null, null, null, null);

    // El alta con un tipo ajeno responde 409 "El tipo de permiso no existe o est00e1 inactivo" (la RLS lo oculta): rechazo sin revelar nada de B.
    private static async Task AssertTipoAjenoRechazado(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("no existe", await r.Content.ReadAsStringAsync());
    }

    private async Task AssertSolicitudBIntacta(Mundo m)
    {
        await using var db = m.D.Admin();
        var s = await db.SolicitudesPermiso.SingleAsync(x => x.Id == m.SolB);
        Assert.Equal(EstadoSolicitudPermiso.Solicitada, s.Estado);
        Assert.Null(s.FechaResolucion);
        Assert.Equal(m.InstB, s.InstitucionId);
    }

    [Fact]
    public async Task Los_ids_de_B_son_reales_y_el_actor_si_ve_lo_suyo()
    {
        var m = await Armar("real");
        await using var db = m.D.Admin();
        Assert.True(await db.SolicitudesPermiso.AnyAsync(s => s.Id == m.SolB && s.InstitucionId == m.InstB));
        Assert.True(await db.TiposPermiso.AnyAsync(t => t.Id == m.TipoB && t.InstitucionId == m.InstB));
        // Control positivo: el mismo actor SI ve lo suyo, por lo que un 404/vacio sobre B es aislamiento y no un fallo del harness.
        var bandeja = (await m.CA.GetFromJsonAsync<Bandeja>("/permisos/bandeja"))!;
        Assert.Contains(m.SolA, bandeja.Items.Select(i => i.Id));
        Assert.Contains(m.TipoA, (await m.CA.GetFromJsonAsync<List<TipoDto>>("/permisos/config/tipos"))!.Select(t => t.Id));
        Assert.Equal(HttpStatusCode.OK, (await m.CA.GetAsync($"/personas/{m.PersonaA}/permisos")).StatusCode);
    }

    [Fact]
    public async Task Config_de_tipos_no_lista_ni_modifica_los_de_B()
    {
        var m = await Armar("cfg");
        var lista = (await m.CA.GetFromJsonAsync<List<TipoDto>>("/permisos/config/tipos"))!;
        Assert.DoesNotContain(m.TipoB, lista.Select(t => t.Id));
        Assert.DoesNotContain(m.TipoB, (await m.CA.GetFromJsonAsync<List<TipoDto>>("/permisos/config/tipos?soloActivos=true"))!.Select(t => t.Id));

        var put = await m.CA.PutAsJsonAsync($"/permisos/config/tipos/{m.TipoB}",
            new { nombre = "Hackeado", codigo = "HK", conGoce = true, unidadMedida = "Dias", afectaAntiguedad = false, topeAnual = 1, requiereJustificacion = false, activo = false });
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);

        await using var db = m.D.Admin();
        var t = await db.TiposPermiso.SingleAsync(x => x.Id == m.TipoB);
        Assert.Equal("TTB", t.Nombre);
        Assert.Equal("TB", t.Codigo);
        Assert.True(t.Activo);
        Assert.Equal(m.InstB, t.InstitucionId);
    }

    [Fact]
    public async Task Endpoints_de_RH_sobre_la_persona_de_B_dan_404_y_no_crean_ni_cancelan_nada()
    {
        var m = await Armar("rh");
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.GetAsync($"/personas/{m.PersonaB}/permisos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.GetAsync($"/personas/{m.PersonaB}/permisos/saldos?anio=2027")).StatusCode);
        // Alta con persona de B y tipo de B / de A.
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaB}/permisos", AltaDias(m.TipoB))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaB}/permisos", AltaDias(m.TipoA))).StatusCode);
        // Cancelar la solicitud de B por la ruta de la persona de B y por la de una persona de A.
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.PostAsync($"/personas/{m.PersonaB}/permisos/{m.SolB}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.PostAsync($"/personas/{m.PersonaA}/permisos/{m.SolB}/cancelar", null)).StatusCode);
        // Alta para persona de A usando el tipo de B: no debe crearse.
        await AssertTipoAjenoRechazado(await m.CA.PostAsJsonAsync($"/personas/{m.PersonaA}/permisos", AltaOtraSemana(m.TipoB)));

        await AssertSolicitudBIntacta(m);
        await using var db = m.D.Admin();
        Assert.Equal(1, await db.SolicitudesPermiso.CountAsync(s => s.InstitucionId == m.InstB));
        Assert.False(await db.SolicitudesPermiso.AnyAsync(s => s.InstitucionId == m.InstA && s.TipoPermisoId == m.TipoB));
    }

    [Fact]
    public async Task Bandeja_de_A_no_contiene_las_solicitudes_de_B()
    {
        var m = await Armar("band");
        var bandeja = (await m.CA.GetFromJsonAsync<Bandeja>("/permisos/bandeja"))!;
        Assert.DoesNotContain(m.SolB, bandeja.Items.Select(i => i.Id));
        Assert.Equal(1, bandeja.Total);
    }

    [Fact]
    public async Task Aprobar_y_rechazar_una_solicitud_de_B_da_404_y_B_queda_intacta()
    {
        var m = await Armar("res");
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.PostAsync($"/permisos/{m.SolB}/aprobar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await m.CA.PostAsJsonAsync($"/permisos/{m.SolB}/rechazar", new { motivo = "Intento cruzado" })).StatusCode);
        await AssertSolicitudBIntacta(m);
        await using var db = m.D.Admin();
        Assert.False(await db.Bitacora.AnyAsync(b => b.EntidadId == m.SolB.ToString() && b.Accion.StartsWith("permiso_solicitud")));
        // Control positivo: sobre su propia solicitud el mismo actor si resuelve (200), por lo que el 404 anterior es aislamiento.
        Assert.Equal(HttpStatusCode.OK, (await m.CA.PostAsync($"/permisos/{m.SolA}/aprobar", null)).StatusCode);
    }

    [Fact]
    public async Task Autoservicio_de_A_no_alcanza_ids_de_B()
    {
        var m = await Armar("me");
        Assert.Equal(HttpStatusCode.NotFound, (await m.CPropioA.PostAsync($"/me/permisos/{m.SolB}/cancelar", null)).StatusCode);
        await AssertTipoAjenoRechazado(await m.CPropioA.PostAsJsonAsync("/me/permisos", AltaOtraSemana(m.TipoB)));

        var propias = (await m.CPropioA.GetFromJsonAsync<List<SolDto>>("/me/permisos/solicitudes"))!;
        Assert.DoesNotContain(m.SolB, propias.Select(s => s.Id));
        Assert.Contains(m.SolA, propias.Select(s => s.Id));
        var saldos = await m.CPropioA.GetStringAsync("/me/permisos/saldos");
        Assert.DoesNotContain("TTB", saldos);
        Assert.Contains("TTA", saldos);

        await AssertSolicitudBIntacta(m);
        await using var db = m.D.Admin();
        Assert.False(await db.SolicitudesPermiso.AnyAsync(s => s.InstitucionId == m.InstA && s.TipoPermisoId == m.TipoB));
    }
}
