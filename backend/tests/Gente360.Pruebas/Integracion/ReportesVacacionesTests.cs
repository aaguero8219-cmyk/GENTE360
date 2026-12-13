using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Reportes;
using Gente360.Infraestructura.Vacaciones;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Agregado de vacaciones (devengado vs consumido): debe coincidir con el saldo real y aislar instituciones.</summary>
public class ReportesVacacionesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Corte = new(2026, 6, 30);

    private sealed record Sembrado(long Inst, long Unidad, long P1, long P2, long P3);

    private static Persona Nueva(long inst, string id, string nombre, long? unidad, long? programa, DateOnly baseAnt) => new()
    {
        InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = id,
        Nombre = nombre, PrimerApellido = "Mora", Estado = EstadoPersona.Activo, UnidadId = unidad, ProgramaVacacionesId = programa,
        FechaIngreso = baseAnt, FechaBaseAntiguedad = baseAnt, FechaCreacion = DateTimeOffset.UtcNow,
    };

    private async Task<Sembrado> Sembrar(DatosTenant d, string codigo, int escala)
    {
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + codigo, Nombre = "Unidad " + codigo };
        db.Unidades.Add(u);
        var prog = new ProgramaVacaciones { InstitucionId = inst, Nombre = "Programa " + codigo };
        prog.Tramos.Add(new TramoVacaciones { InstitucionId = inst, DesdeMeses = 0, DiasHabilesPorAnio = 10 });
        prog.Tramos.Add(new TramoVacaciones { InstitucionId = inst, DesdeMeses = 60, DiasHabilesPorAnio = 12 });
        db.ProgramasVacaciones.Add(prog);
        await db.SaveChangesAsync();
        var p1 = Nueva(inst, codigo + "-1", "Ana", u.Id, prog.Id, new DateOnly(2020, 1, 1));
        var p2 = Nueva(inst, codigo + "-2", "Beto", u.Id, prog.Id, new DateOnly(2022, 3, 15));
        var p3 = Nueva(inst, codigo + "-3", "Carla", null, null, new DateOnly(2021, 1, 1)); // sin programa ni unidad
        db.Personas.AddRange(p1, p2, p3);
        await db.SaveChangesAsync();
        db.PeriodosNoComputables.Add(new PeriodoNoComputable
        {
            InstitucionId = inst, PersonaId = p2.Id, Desde = new DateOnly(2023, 1, 1), Hasta = new DateOnly(2023, 6, 30), FechaCreacion = DateTimeOffset.UtcNow,
        });
        SolicitudVacaciones S(long persona, EstadoSolicitud est, DateOnly desde, int dias) => new()
        {
            InstitucionId = inst, PersonaId = persona, FechaDesde = desde, FechaHasta = desde.AddDays(dias),
            DiasHabiles = dias, Estado = est, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesVacaciones.AddRange(
            S(p1.Id, EstadoSolicitud.Aprobada, new DateOnly(2026, 2, 2), 5 * escala),
            S(p1.Id, EstadoSolicitud.Aprobada, new DateOnly(2026, 4, 6), 3),
            S(p1.Id, EstadoSolicitud.Solicitada, new DateOnly(2026, 8, 3), 4),
            S(p1.Id, EstadoSolicitud.Rechazada, new DateOnly(2026, 9, 7), 6),
            S(p1.Id, EstadoSolicitud.Cancelada, new DateOnly(2026, 10, 5), 7),
            S(p1.Id, EstadoSolicitud.Aprobada, new DateOnly(2025, 3, 3), 9), // otro anio: reserva pero no consume
            S(p2.Id, EstadoSolicitud.Aprobada, new DateOnly(2026, 5, 4), 2),
            S(p3.Id, EstadoSolicitud.Aprobada, new DateOnly(2026, 5, 4), 1),
            S(p3.Id, EstadoSolicitud.Solicitada, new DateOnly(2026, 7, 6), 2));
        await db.SaveChangesAsync();
        return new Sembrado(inst, u.Id, p1.Id, p2.Id, p3.Id);
    }

    private ReportesConsulta Servicio(long inst) => new(pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }));

    private async Task<(Sembrado A, Sembrado B)> Dos(string tag)
    {
        var d = new DatosTenant(pg);
        return (await Sembrar(d, "vac-a-" + tag, 1), await Sembrar(d, "vac-b-" + tag, 10));
    }

    [Fact]
    public async Task Devengado_reservado_y_disponible_coinciden_con_el_saldo_real()
    {
        var (a, _) = await Dos("saldo");
        var filas = await Servicio(a.Inst).VacacionesDetalleAsync(a.Inst, Corte);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a.Inst });
        var saldo = new SaldoVacacionesServicio(new PersonaRepositorio(db), new PeriodoNoComputableRepositorio(db),
            new ProgramaVacacionesRepositorio(db), new PeriodoVacacionesRepositorio(db));
        var solicitudes = new SolicitudVacacionesRepositorio(db);
        foreach (var (id, ident) in new[] { (a.P1, "vac-a-saldo-1"), (a.P2, "vac-a-saldo-2") })
        {
            var esperado = await saldo.CalcularAsync(a.Inst, id, Corte);
            var f = Assert.Single(filas, x => x.Identificacion == ident);
            var devengado = esperado.Periodos.Sum(p => p.Devengado);
            var reservado = await solicitudes.ReservadoAsync(a.Inst, id);
            Assert.True(devengado > 0m);
            Assert.Equal(devengado, f.Devengado);
            Assert.Equal(reservado, f.Reservado);
            Assert.Equal(esperado.TotalDisponible - reservado, f.Disponible);
        }
        Assert.Equal("Programa vac-a-saldo", filas.Single(x => x.Identificacion == "vac-a-saldo-1").Programa);
    }

    [Fact]
    public async Task Persona_sin_programa_no_suma_devengado()
    {
        var (a, _) = await Dos("sinprog");
        var svc = Servicio(a.Inst);
        var filas = await svc.VacacionesDetalleAsync(a.Inst, Corte);
        var f = Assert.Single(filas, x => x.Identificacion == "vac-a-sinprog-3");
        Assert.Equal(0m, f.Devengado);
        Assert.Equal("(sin programa)", f.Programa);
        Assert.Equal("(sin unidad)", f.Unidad);
        Assert.Equal(3, f.Reservado);
        var r = await svc.VacacionesAsync(a.Inst, Corte);
        Assert.Equal(filas.Where(x => x.Programa != "(sin programa)").Sum(x => x.Devengado), r.TotalDevengado);
    }

    [Fact]
    public async Task Consumido_solo_cuenta_aprobadas_del_anio_del_corte()
    {
        var (a, _) = await Dos("cons");
        var filas = await Servicio(a.Inst).VacacionesDetalleAsync(a.Inst, Corte);
        var p1 = Assert.Single(filas, x => x.Identificacion == "vac-a-cons-1");
        Assert.Equal(8, p1.Consumido);   // 5 + 3 aprobadas 2026; no Solicitada/Rechazada/Cancelada ni 2025
        Assert.Equal(21, p1.Reservado);  // 5 + 3 + 4 (Solicitada) + 9 (Aprobada 2025)
        Assert.Equal(2, filas.Single(x => x.Identificacion == "vac-a-cons-2").Consumido);
        Assert.Equal(1, filas.Single(x => x.Identificacion == "vac-a-cons-3").Consumido);
    }

    [Fact]
    public async Task Totales_por_unidad_cuadran_con_los_de_la_institucion()
    {
        var (a, _) = await Dos("tot");
        var r = await Servicio(a.Inst).VacacionesAsync(a.Inst, Corte);
        Assert.Equal(2, r.PorUnidad.Count);
        var u = Assert.Single(r.PorUnidad, x => x.UnidadId == a.Unidad);
        Assert.Equal("Unidad vac-a-tot", u.Unidad);
        Assert.Equal(23, u.Reservado); // P1 21 + P2 2
        Assert.Equal(10, u.Consumido); // 8 + 2
        var s = Assert.Single(r.PorUnidad, x => x.UnidadId == null);
        Assert.Equal("(sin unidad)", s.Unidad);
        Assert.Equal(0m, s.Devengado);
        Assert.Equal(r.TotalDevengado, r.PorUnidad.Sum(x => x.Devengado));
        Assert.Equal(r.TotalReservado, r.PorUnidad.Sum(x => x.Reservado));
        Assert.Equal(r.TotalDisponible, r.PorUnidad.Sum(x => x.Disponible));
        Assert.Equal(r.TotalConsumido, r.PorUnidad.Sum(x => x.Consumido));
        Assert.Equal(11, r.TotalConsumido);
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var (a, b) = await Dos("aisl");
        var ra = await Servicio(a.Inst).VacacionesAsync(a.Inst, Corte);
        var rb = await Servicio(b.Inst).VacacionesAsync(b.Inst, Corte);
        Assert.Equal(11, ra.TotalConsumido);   // 5+3+2+1
        Assert.Equal(56, rb.TotalConsumido);   // B escala 10: 50+3+2+1
        Assert.DoesNotContain(await Servicio(a.Inst).VacacionesDetalleAsync(a.Inst, Corte), x => x.Identificacion.StartsWith("vac-b-"));
    }
}
