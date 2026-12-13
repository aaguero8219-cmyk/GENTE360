using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Backfill de boletas anteriores al modelo por periodos: dias + movimientos de Consumo reconstruidos, idempotente.</summary>
public class BackfillVacacionesPeriodosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private sealed class RelojFijo(DateOnly hoy) : IReloj { public DateOnly HoyCR() => hoy; }

    private async Task<(DatosTenant D, long Inst, long Persona)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await VacSiembra.Persona(d, inst, codigo, null);
        return (d, inst, persona);
    }

    private async Task<ReporteBackfill> Correr(long inst, bool dryRun)
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var reloj = new RelojFijo(new DateOnly(2026, 12, 12));
        var saldos = new SaldoVacacionesServicio(new PersonaRepositorio(db), new PeriodoNoComputableRepositorio(db),
            new ProgramaVacacionesRepositorio(db), new PeriodoVacacionesRepositorio(db), reloj);
        return await new BackfillVacacionesPeriodos(db, saldos, new FeriadoRepositorio(db), reloj).EjecutarAsync(inst, dryRun);
    }

    private static int Habiles(DateOnly d, DateOnly h) => CalendarioHabil.DiasHabiles(d, h, new HashSet<DateOnly>());

    [Fact]
    public async Task Materializa_periodos_y_convierte_boletas()
    {
        var (d, inst, persona) = await Entorno("bf-conv");
        var sol = await VacSiembra.Solicitud(d, inst, persona, Lun, Vie, 5, estado: EstadoSolicitud.Aprobada);

        var r = await Correr(inst, false);

        Assert.Equal(1, r.PersonasConPeriodos);
        Assert.Equal(1, r.BoletasConvertidas);
        Assert.Empty(r.Negativos);
        await using var db = d.Admin();
        Assert.True(await db.PeriodosVacaciones.CountAsync(x => x.PersonaId == persona) >= 7); // 6 cerrados + en curso
        var dias = await db.DiasVacaciones.Where(x => x.SolicitudId == sol).ToListAsync();
        Assert.Equal(5m, dias.Sum(x => x.Fraccion));
        var movs = await db.MovimientosVacaciones.Where(x => x.SolicitudId == sol).ToListAsync();
        Assert.All(movs, m => Assert.Equal(TipoMovimiento.Consumo, m.Tipo));
        Assert.Equal(5m, movs.Sum(x => x.Dias));
        // FIFO: sale del periodo mas viejo.
        var p1 = await db.PeriodosVacaciones.SingleAsync(x => x.PersonaId == persona && x.AnioOrdinal == 1);
        Assert.Equal(5m, movs.Where(m => m.PeriodoId == p1.Id).Sum(m => m.Dias));
        Assert.Equal(TipoBoleta.Madre, (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == sol)).Tipo);
        Assert.Equal(5m, (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == sol)).DiasHabiles);
    }

    [Fact]
    public async Task Dry_run_no_escribe_pero_reporta()
    {
        var (d, inst, persona) = await Entorno("bf-dry");
        var sol = await VacSiembra.Solicitud(d, inst, persona, Lun, Vie, 5, estado: EstadoSolicitud.Solicitada);

        var r = await Correr(inst, true);

        Assert.Equal(1, r.BoletasConvertidas);
        Assert.Equal(1, r.PersonasConPeriodos);
        await using var db = d.Admin();
        Assert.Equal(0, await db.PeriodosVacaciones.CountAsync(x => x.PersonaId == persona));
        Assert.Equal(0, await db.DiasVacaciones.CountAsync(x => x.SolicitudId == sol));
        Assert.Equal(0, await db.MovimientosVacaciones.CountAsync(x => x.SolicitudId == sol));
    }

    [Fact]
    public async Task Idempotente_no_duplica()
    {
        var (d, inst, persona) = await Entorno("bf-idem");
        var sol = await VacSiembra.Solicitud(d, inst, persona, Lun, Vie, 5, estado: EstadoSolicitud.Aprobada);

        await Correr(inst, false);
        var segunda = await Correr(inst, false);

        Assert.Equal(0, segunda.BoletasConvertidas);
        await using var db = d.Admin();
        Assert.Equal(5, await db.DiasVacaciones.CountAsync(x => x.SolicitudId == sol));
        Assert.Equal(5m, (await db.MovimientosVacaciones.Where(x => x.SolicitudId == sol).ToListAsync()).Sum(m => m.Dias));
        var saldo = new SaldoVacacionesServicio(new PersonaRepositorio(db), new PeriodoNoComputableRepositorio(db),
            new ProgramaVacacionesRepositorio(db), new PeriodoVacacionesRepositorio(db));
        Assert.Equal(5m, (await saldo.CalcularAsync(inst, persona, new DateOnly(2026, 12, 12))).Periodos.Sum(p => p.Consumido));
    }

    [Fact]
    public async Task Reporta_negativos_sin_abortar()
    {
        var (d, inst, persona) = await Entorno("bf-neg");
        var hasta = new DateOnly(2027, 7, 30);
        var total = Habiles(Lun, hasta);
        var sol = await VacSiembra.Solicitud(d, inst, persona, Lun, hasta, total, estado: EstadoSolicitud.Aprobada);

        var r = await Correr(inst, false);

        var neg = Assert.Single(r.Negativos);
        Assert.Equal(persona, neg.PersonaId);
        Assert.True(neg.Negativo < 0m);
        Assert.Equal(1, r.BoletasConvertidas);
        await using var db = d.Admin();
        Assert.Equal(total, (await db.DiasVacaciones.Where(x => x.SolicitudId == sol).ToListAsync()).Sum(x => x.Fraccion));
        Assert.Equal(total, (await db.MovimientosVacaciones.Where(x => x.SolicitudId == sol).ToListAsync()).Sum(x => x.Dias));
    }

    [Fact]
    public async Task Rechazadas_y_canceladas_llevan_dias_sin_movimientos()
    {
        var (d, inst, persona) = await Entorno("bf-rech");
        var rech = await VacSiembra.Solicitud(d, inst, persona, Lun, Vie, 5, estado: EstadoSolicitud.Rechazada);
        var canc = await VacSiembra.Solicitud(d, inst, persona, Lun.AddDays(7), Vie.AddDays(7), 5, estado: EstadoSolicitud.Cancelada);

        var r = await Correr(inst, false);

        Assert.Equal(2, r.BoletasConvertidas);
        await using var db = d.Admin();
        foreach (var id in new[] { rech, canc })
        {
            Assert.Equal(5m, (await db.DiasVacaciones.Where(x => x.SolicitudId == id).ToListAsync()).Sum(x => x.Fraccion));
            Assert.Equal(0, await db.MovimientosVacaciones.CountAsync(x => x.SolicitudId == id));
        }
        Assert.Equal(0, await db.MovimientosVacaciones.CountAsync(x => x.PeriodoId != 0 && db.PeriodosVacaciones.Any(p => p.Id == x.PeriodoId && p.PersonaId == persona)));
    }

    [Fact]
    public async Task Preserva_DiasHabiles_historico_aunque_haya_feriados()
    {
        var (d, inst, persona) = await Entorno("bf-fer");
        await VacSiembra.Feriado(d, inst, new DateOnly(2027, 3, 3));
        var igual = await VacSiembra.Solicitud(d, inst, persona, Lun, Vie, 5, estado: EstadoSolicitud.Aprobada);     // historico conto el feriado
        var menos = await VacSiembra.Solicitud(d, inst, persona, Lun.AddDays(7), Vie.AddDays(7), 4, estado: EstadoSolicitud.Aprobada);

        await Correr(inst, false);

        await using var db = d.Admin();
        Assert.Equal(5m, (await db.DiasVacaciones.Where(x => x.SolicitudId == igual).ToListAsync()).Sum(x => x.Fraccion));
        Assert.Equal(5m, (await db.MovimientosVacaciones.Where(x => x.SolicitudId == igual).ToListAsync()).Sum(x => x.Dias));
        Assert.Equal(4m, (await db.DiasVacaciones.Where(x => x.SolicitudId == menos).ToListAsync()).Sum(x => x.Fraccion));
        Assert.Equal(4m, (await db.MovimientosVacaciones.Where(x => x.SolicitudId == menos).ToListAsync()).Sum(x => x.Dias));
    }

    [Fact]
    public async Task No_toca_boletas_que_ya_tienen_dias_y_el_saldo_acumula_en_FIFO()
    {
        var (d, inst, persona) = await Entorno("bf-fifo");
        // Dos boletas viejas de 8 dias: la 2a desborda el periodo 1 (10 dias) y sigue en el 2.
        var a = await VacSiembra.Solicitud(d, inst, persona, Lun, Lun.AddDays(11), 8, estado: EstadoSolicitud.Aprobada);
        var b = await VacSiembra.Solicitud(d, inst, persona, Lun.AddDays(28), Lun.AddDays(39), 8, estado: EstadoSolicitud.Aprobada);

        await Correr(inst, false);

        await using var db = d.Admin();
        var p = await db.PeriodosVacaciones.Where(x => x.PersonaId == persona).OrderBy(x => x.AnioOrdinal).ToListAsync();
        var porPeriodo = await db.MovimientosVacaciones.Where(x => x.SolicitudId == a || x.SolicitudId == b)
            .GroupBy(x => x.PeriodoId).Select(g => new { g.Key, S = g.Sum(x => x.Dias) }).ToListAsync();
        Assert.Equal(10m, porPeriodo.Single(x => x.Key == p[0].Id).S);
        Assert.Equal(6m, porPeriodo.Single(x => x.Key == p[1].Id).S);
    }

    [Fact]
    public async Task Boleta_aprobada_antigua_sirve_de_madre_de_reintegro()
    {
        var (d, inst, persona) = await Entorno("bf-madre");
        var sol = await VacSiembra.Solicitud(d, inst, persona, Lun, Vie, 5, estado: EstadoSolicitud.Aprobada);
        await Correr(inst, false);
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@bf-madre.test", null,
            ("expediente", "ver"), ("expediente", "editar"), ("personas", "ver.todas")), inst);

        var r = await rh.PostAsJsonAsync($"/personas/{persona}/vacaciones/{sol}/reintegro", new VacSiembra.AltaDto([new VacSiembra.DiaDto(Lun, 1m)]));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    [Fact]
    public async Task Endpoint_exige_permiso_y_por_defecto_es_dry_run()
    {
        var (d, inst, persona) = await Entorno("bf-api");
        var sol = await VacSiembra.Solicitud(d, inst, persona, Lun, Vie, 5, estado: EstadoSolicitud.Aprobada);
        var sin = d.Cliente(await d.UsuarioPoblacion(inst, "sin@bf-api.test", null, ("expediente", "ver")), inst);
        var admin = d.Cliente(await d.UsuarioPoblacion(inst, "adm@bf-api.test", null, ("vacaciones", "configurar")), inst);

        Assert.Equal(HttpStatusCode.Forbidden, (await sin.PostAsync("/vacaciones/backfill-periodos", null)).StatusCode);
        var dry = await admin.PostAsync("/vacaciones/backfill-periodos", null);
        Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
        await using (var db = d.Admin()) Assert.Equal(0, await db.DiasVacaciones.CountAsync(x => x.SolicitudId == sol));

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/vacaciones/backfill-periodos?dryRun=false", null)).StatusCode);
        await using (var db = d.Admin()) Assert.Equal(5, await db.DiasVacaciones.CountAsync(x => x.SolicitudId == sol));
    }
}
