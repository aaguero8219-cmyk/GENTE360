using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Boleta hija de reintegro: devuelve dias trabajados a los periodos de donde salieron; solo al aprobarse.</summary>
public class VacacionesReintegroTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Lun = new(2027, 3, 1);

    private sealed record Mundo(DatosTenant D, long Inst, long Persona, HttpClient Yo, HttpClient Ap, HttpClient Rh);

    private async Task<Mundo> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var unidad = await VacSiembra.Unidad(d, inst, "U", null);
        var persona = await VacSiembra.Persona(d, inst, codigo, unidad);
        var yo = d.Cliente(await d.UsuarioPoblacion(inst, "yo@" + codigo + ".test", persona), inst);
        var aprobadora = await VacSiembra.Persona(d, inst, codigo + "-ap", null, false);
        await VacSiembra.Aprobador(d, inst, unidad, aprobadora);
        var ap = d.Cliente(await d.UsuarioPoblacion(inst, "ap@" + codigo + ".test", aprobadora), inst);
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@" + codigo + ".test", null,
            ("expediente", "ver"), ("expediente", "editar"), ("personas", "ver.todas")), inst);
        return new Mundo(d, inst, persona, yo, ap, rh);
    }

    private static async Task<long> Madre(Mundo m, params (DateOnly F, decimal Fr)[] dias)
    {
        var r = await m.Yo.PostAsJsonAsync("/me/vacaciones", new VacSiembra.AltaDto(dias.Select(x => new VacSiembra.DiaDto(x.F, x.Fr)).ToList()));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!.Id;
        Assert.Equal(HttpStatusCode.OK, (await m.Ap.PostAprobarAsync($"/vacaciones/{id}/aprobar")).StatusCode);
        return id;
    }

    private static Task<HttpResponseMessage> Hija(Mundo m, long madre, params (DateOnly F, decimal Fr)[] dias) =>
        m.Yo.PostAsJsonAsync($"/me/vacaciones/{madre}/reintegro", new VacSiembra.AltaDto(dias.Select(x => new VacSiembra.DiaDto(x.F, x.Fr)).ToList()));

    private static async Task<long> HijaOk(Mundo m, long madre, params (DateOnly F, decimal Fr)[] dias)
    {
        var r = await Hija(m, madre, dias);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!.Id;
    }

    private static Task<VacSiembra.SaldoDto> Saldo(Mundo m) =>
        m.Yo.GetFromJsonAsync<VacSiembra.SaldoDto>("/me/vacaciones/saldo")!;

    [Fact]
    public async Task Reintegro_devuelve_al_periodo_exacto_solo_al_aprobar()
    {
        var m = await Armar("vr-exacto");
        var madre = await Madre(m, (Lun, 1m));
        var antes = await Saldo(m);
        Assert.Equal(1m, antes.Periodos.Single(p => p.Consumido > 0).Consumido);

        var hija = await HijaOk(m, madre, (Lun, 1m));
        var pendiente = await Saldo(m);
        Assert.Equal(antes.TotalDisponible, pendiente.TotalDisponible); // pendiente: no mueve saldo
        Assert.Equal(0m, pendiente.Periodos.Sum(p => p.Reintegrado));
        Assert.Equal(0m, pendiente.Reservado);

        Assert.Equal(HttpStatusCode.OK, (await m.Ap.PostAprobarAsync($"/vacaciones/{hija}/aprobar")).StatusCode);
        var despues = await Saldo(m);
        var p1 = antes.Periodos.Single(p => p.Consumido > 0);
        var p2 = despues.Periodos.Single(p => p.AnioOrdinal == p1.AnioOrdinal);
        Assert.Equal(1m, p2.Reintegrado);
        Assert.Equal(antes.TotalDisponible + 1m, despues.TotalDisponible);
        Assert.Equal(1m, despues.Periodos.Sum(p => p.Reintegrado));

        await using var db = m.D.Admin();
        var s = await db.SolicitudesVacaciones.SingleAsync(x => x.Id == hija);
        Assert.Equal(TipoBoleta.Hija, s.Tipo);
        Assert.Equal(madre, s.BoletaMadreId);
        Assert.Equal(EstadoSolicitud.Aprobada, s.Estado);
    }

    [Fact]
    public async Task Hija_no_choca_con_los_dias_de_su_madre_y_no_cuenta_como_reservado()
    {
        var m = await Armar("vr-solape");
        var madre = await Madre(m, (Lun, 1m), (Lun.AddDays(1), 1m));
        var r = await Hija(m, madre, (Lun, 1m), (Lun.AddDays(1), 0.5m));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!;
        Assert.Equal("Solicitada", s.Estado);
        Assert.Equal(1.5m, s.DiasHabiles);
        Assert.Equal(2, s.Dias!.Count);
    }

    [Fact]
    public async Task Medio_ahora_medio_despues_y_un_tercero_da_409()
    {
        var m = await Armar("vr-medio");
        var madre = await Madre(m, (Lun, 1m));
        var a = await HijaOk(m, madre, (Lun, 0.5m));
        Assert.Equal(HttpStatusCode.OK, (await m.Ap.PostAprobarAsync($"/vacaciones/{a}/aprobar")).StatusCode);
        var b = await HijaOk(m, madre, (Lun, 0.5m));
        Assert.Equal(HttpStatusCode.OK, (await m.Ap.PostAprobarAsync($"/vacaciones/{b}/aprobar")).StatusCode);

        Assert.Equal(1m, (await Saldo(m)).Periodos.Sum(p => p.Reintegrado));
        Assert.Equal(HttpStatusCode.Conflict, (await Hija(m, madre, (Lun, 0.5m))).StatusCode);
    }

    [Fact]
    public async Task Una_hija_pendiente_tambien_reserva_el_dia_para_el_tope()
    {
        var m = await Armar("vr-pend");
        var madre = await Madre(m, (Lun, 1m));
        await HijaOk(m, madre, (Lun, 1m)); // pendiente
        Assert.Equal(HttpStatusCode.Conflict, (await Hija(m, madre, (Lun, 0.5m))).StatusCode);
    }

    [Fact]
    public async Task Mas_de_lo_consumido_da_409()
    {
        var m = await Armar("vr-sobre");
        var madre = await Madre(m, (Lun, 0.5m));
        Assert.Equal(HttpStatusCode.Conflict, (await Hija(m, madre, (Lun, 1m))).StatusCode);
    }

    [Fact]
    public async Task No_se_puede_reintegrar_dia_fuera_de_la_madre()
    {
        var m = await Armar("vr-fuera");
        var madre = await Madre(m, (Lun, 1m));
        Assert.Equal(HttpStatusCode.BadRequest, (await Hija(m, madre, (Lun.AddDays(1), 1m))).StatusCode);
    }

    [Fact]
    public async Task Validaciones_de_forma_dan_400()
    {
        var m = await Armar("vr-forma");
        var madre = await Madre(m, (Lun, 1m));
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Yo.PostAsJsonAsync($"/me/vacaciones/{madre}/reintegro", new VacSiembra.AltaDto([]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Hija(m, madre, (Lun, 0.3m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Hija(m, madre, (Lun, 0.5m), (Lun, 0.5m))).StatusCode);
    }

    [Fact]
    public async Task Rechazo_de_hija_no_reintegra()
    {
        var m = await Armar("vr-rech");
        var madre = await Madre(m, (Lun, 1m));
        var antes = await Saldo(m);
        var hija = await HijaOk(m, madre, (Lun, 1m));

        var r = await m.Ap.PostAsJsonAsync($"/vacaciones/{hija}/rechazar", new VacSiembra.MotivoDto("no"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var despues = await Saldo(m);
        Assert.Equal(antes.TotalDisponible, despues.TotalDisponible);
        Assert.Equal(0m, despues.Periodos.Sum(p => p.Reintegrado));
        await using var db = m.D.Admin();
        Assert.False(await db.MovimientosVacaciones.AnyAsync(x => x.SolicitudId == hija));
        // y la madre sigue intacta; el dia vuelve a poder reintegrarse
        Assert.Equal(EstadoSolicitud.Aprobada, (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == madre)).Estado);
        await HijaOk(m, madre, (Lun, 1m));
    }

    [Fact]
    public async Task Reintegro_reparte_proporcional_si_el_dia_estaba_partido()
    {
        var m = await Armar("vr-parte");
        // 9.5 dias agotan casi todo el periodo 1 (10 dias); la boleta de un dia queda partida 0.5/0.5 entre periodo 1 y 2.
        var relleno = new List<(DateOnly, decimal)>();
        for (var n = 0; n < 9; n++) relleno.Add((Lun.AddDays(n < 5 ? n : n + 2), 1m)); // lun-vie y lun-jue
        relleno.Add((Lun.AddDays(11), 0.5m)); // viernes 12
        await Madre(m, relleno.ToArray());
        var partida = Lun.AddDays(14); // lunes 15
        var madre = await Madre(m, (partida, 1m));
        var antes = await Saldo(m);
        var ord = antes.Periodos.Where(p => p.Consumido > 0).OrderBy(p => p.AnioOrdinal).ToList();
        Assert.Equal(2, ord.Count);
        Assert.Equal(10m, ord[0].Consumido);
        Assert.Equal(0.5m, ord[1].Consumido);

        var hija = await HijaOk(m, madre, (partida, 1m));
        Assert.Equal(HttpStatusCode.OK, (await m.Ap.PostAprobarAsync($"/vacaciones/{hija}/aprobar")).StatusCode);

        var despues = await Saldo(m);
        Assert.Equal(0.5m, despues.Periodos.Single(p => p.AnioOrdinal == ord[0].AnioOrdinal).Reintegrado);
        Assert.Equal(0.5m, despues.Periodos.Single(p => p.AnioOrdinal == ord[1].AnioOrdinal).Reintegrado);
    }

    [Fact]
    public async Task Madre_no_aprobada_o_ajena_o_inexistente_no_admite_reintegro()
    {
        var m = await Armar("vr-madre");
        var r = await m.Yo.PostAsJsonAsync("/me/vacaciones", new VacSiembra.AltaDto([new(Lun, 1m)]));
        var pendiente = (await r.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!.Id;
        Assert.Equal(HttpStatusCode.Conflict, (await Hija(m, pendiente, (Lun, 1m))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Hija(m, 999999, (Lun, 1m))).StatusCode);

        var otro = await Armar("vr-madre2");
        var ajena = await Madre(otro, (Lun, 1m));
        Assert.Equal(HttpStatusCode.NotFound, (await Hija(m, ajena, (Lun, 1m))).StatusCode);
    }

    [Fact]
    public async Task Una_hija_no_puede_ser_madre_de_otra()
    {
        var m = await Armar("vr-nieta");
        var madre = await Madre(m, (Lun, 1m));
        var hija = await HijaOk(m, madre, (Lun, 1m));
        Assert.Equal(HttpStatusCode.OK, (await m.Ap.PostAprobarAsync($"/vacaciones/{hija}/aprobar")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Hija(m, hija, (Lun, 1m))).StatusCode);
    }

    [Fact]
    public async Task Alta_por_rh_sobre_la_persona()
    {
        var m = await Armar("vr-rh");
        var madre = await Madre(m, (Lun, 1m));
        var r = await m.Rh.PostAsJsonAsync($"/personas/{m.Persona}/vacaciones/{madre}/reintegro", new VacSiembra.AltaDto([new(Lun, 0.5m)]));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.Rh.PostAsJsonAsync($"/personas/{m.Persona + 999}/vacaciones/{madre}/reintegro",
            new VacSiembra.AltaDto([new(Lun, 0.5m)]))).StatusCode);
    }

    [Fact]
    public async Task Hija_propia_no_se_auto_aprueba()
    {
        var m = await Armar("vr-sod");
        var madre = await Madre(m, (Lun, 1m));
        var hija = await HijaOk(m, madre, (Lun, 1m));
        // el funcionario no es aprobador: 403
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Yo.PostAprobarAsync($"/vacaciones/{hija}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Cancelar_hija_pendiente_no_toca_el_saldo()
    {
        var m = await Armar("vr-canc");
        var madre = await Madre(m, (Lun, 1m));
        var antes = await Saldo(m);
        var hija = await HijaOk(m, madre, (Lun, 1m));
        Assert.Equal(HttpStatusCode.OK, (await m.Yo.PostAsync($"/me/vacaciones/{hija}/cancelar", null)).StatusCode);
        var despues = await Saldo(m);
        Assert.Equal(antes.TotalDisponible, despues.TotalDisponible);
        Assert.Equal(0m, despues.Periodos.Sum(p => p.Reintegrado));
    }
}
