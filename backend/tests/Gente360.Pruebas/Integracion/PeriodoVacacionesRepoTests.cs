using Gente360.Dominio.Expediente;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Repos de periodos y libro de movimientos, con el rol de la app (RLS real).</summary>
public class PeriodoVacacionesRepoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string sufijo)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "pvr-" + sufijo,
            Nombre = "Ana", PrimerApellido = "Mora", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static PeriodoCalculado Cerrado(int n) =>
        new(n, new DateOnly(2019 + n, 1, 1), new DateOnly(2020 + n, 1, 1).AddDays(-1), true, 12m);

    private static SolicitudVacaciones Sol(long inst, long persona) => new()
    {
        InstitucionId = inst, PersonaId = persona, FechaDesde = new DateOnly(2026, 3, 2), FechaHasta = new DateOnly(2026, 3, 3),
        DiasHabiles = 2, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
    };

    private static MovimientoVacaciones Mov(long inst, long periodo, TipoMovimiento tipo, decimal dias, bool anulado = false) => new()
    {
        InstitucionId = inst, PeriodoId = periodo, Tipo = tipo, Dias = dias, Anulado = anulado, Fecha = DateTimeOffset.UtcNow, CreadoPor = 1,
    };

    [Fact]
    public async Task Asegurar_inserta_cerrados_y_en_curso_idempotente()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("pvr-idem");
        var persona = await SembrarPersona(datos, inst, "idem");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new PeriodoVacacionesRepositorio(db);
        IReadOnlyList<PeriodoCalculado> calc = [Cerrado(1), Cerrado(2), Cerrado(3), new(4, new DateOnly(2024, 1, 1), null, false, 5m)];

        var primera = await repo.AsegurarAsync(inst, persona, calc);
        var segunda = await repo.AsegurarAsync(inst, persona, calc);

        Assert.Equal(4, primera.Count);
        Assert.Equal(4, segunda.Count);
        Assert.Equal(primera.Select(x => x.Id), segunda.Select(x => x.Id));
        Assert.Equal([1, 2, 3, 4], segunda.Select(x => x.AnioOrdinal).ToArray());
        Assert.False(segunda[3].Cerrado);
        Assert.Null(segunda[3].FechaFin);
        Assert.Equal(4, await db.PeriodosVacaciones.CountAsync(x => x.PersonaId == persona));
    }

    [Fact]
    public async Task Asegurar_cierra_el_periodo_que_paso_a_cerrado()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("pvr-cierra");
        var persona = await SembrarPersona(datos, inst, "cierra");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new PeriodoVacacionesRepositorio(db);

        var antes = await repo.AsegurarAsync(inst, persona, [new PeriodoCalculado(1, new DateOnly(2025, 1, 1), null, false, 3m)]);
        var idOriginal = Assert.Single(antes).Id;
        Assert.False(antes[0].Cerrado);

        var despues = await repo.AsegurarAsync(inst, persona, [new PeriodoCalculado(1, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), true, 12m)]);
        var p = Assert.Single(despues);
        Assert.Equal(idOriginal, p.Id);
        Assert.True(p.Cerrado);
        Assert.Equal(new DateOnly(2025, 12, 31), p.FechaFin);
        Assert.Equal(12m, p.Devengado);
    }

    [Fact]
    public async Task MovimientosPorPeriodo_suma_no_anulados()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("pvr-mov");
        var persona = await SembrarPersona(datos, inst, "mov");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var periodos = new PeriodoVacacionesRepositorio(db);
        var solicitudes = new SolicitudVacacionesRepositorio(db);
        var ps = await periodos.AsegurarAsync(inst, persona, [Cerrado(1), Cerrado(2)]);
        var solId = await solicitudes.CrearAsync(Sol(inst, persona), 1);

        db.MovimientosVacaciones.AddRange(
            new MovimientoVacaciones { InstitucionId = inst, PeriodoId = ps[0].Id, SolicitudId = solId, Tipo = TipoMovimiento.Consumo, Dias = 3, Fecha = DateTimeOffset.UtcNow, CreadoPor = 1 },
            new MovimientoVacaciones { InstitucionId = inst, PeriodoId = ps[0].Id, SolicitudId = solId, Tipo = TipoMovimiento.Consumo, Dias = 2, Fecha = DateTimeOffset.UtcNow, CreadoPor = 1 },
            new MovimientoVacaciones { InstitucionId = inst, PeriodoId = ps[0].Id, SolicitudId = solId, Tipo = TipoMovimiento.Reintegro, Dias = 1, Fecha = DateTimeOffset.UtcNow, CreadoPor = 1 },
            new MovimientoVacaciones { InstitucionId = inst, PeriodoId = ps[0].Id, SolicitudId = solId, Tipo = TipoMovimiento.Consumo, Dias = 9, Anulado = true, Fecha = DateTimeOffset.UtcNow, CreadoPor = 1 },
            new MovimientoVacaciones { InstitucionId = inst, PeriodoId = ps[1].Id, SolicitudId = solId, Tipo = TipoMovimiento.Consumo, Dias = 4, Fecha = DateTimeOffset.UtcNow, CreadoPor = 1 });
        await db.SaveChangesAsync();

        var r = await periodos.MovimientosPorPeriodoAsync(inst, persona);
        Assert.Equal((5m, 1m), r[ps[0].Id]);
        Assert.Equal((4m, 0m), r[ps[1].Id]);
    }

    [Fact]
    public async Task CrearConDias_persiste_todo_en_transaccion()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("pvr-crea");
        var persona = await SembrarPersona(datos, inst, "crea");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var periodos = new PeriodoVacacionesRepositorio(db);
        var repo = new SolicitudVacacionesRepositorio(db);
        var ps = await periodos.AsegurarAsync(inst, persona, [Cerrado(1)]);
        var pid = ps[0].Id;

        var id = await repo.CrearConDiasAsync(Sol(inst, persona),
            [new DiaVacaciones { InstitucionId = inst, Fecha = new DateOnly(2026, 3, 2), Fraccion = 1, PeriodoId = pid },
             new DiaVacaciones { InstitucionId = inst, Fecha = new DateOnly(2026, 3, 3), Fraccion = 1, PeriodoId = pid }],
            [Mov(inst, pid, TipoMovimiento.Consumo, 1), Mov(inst, pid, TipoMovimiento.Consumo, 1)], 1);

        var dias = await repo.DiasDeAsync(inst, id);
        Assert.Equal(2, dias.Count);
        Assert.All(dias, d => Assert.Equal(id, d.SolicitudId));
        var r = await periodos.MovimientosPorPeriodoAsync(inst, persona);
        Assert.Equal((2m, 0m), r[pid]);
        await using var admin = datos.Admin();
        Assert.Equal(2, await admin.MovimientosVacaciones.CountAsync(x => x.SolicitudId == id));
        Assert.True(await admin.Bitacora.AnyAsync(x => x.InstitucionId == inst && x.EntidadId == id.ToString() && x.Accion == "solicitud_vacaciones_alta"));
    }

    [Fact]
    public async Task AnularMovimientos_marca_anulado()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("pvr-anula");
        var persona = await SembrarPersona(datos, inst, "anula");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var periodos = new PeriodoVacacionesRepositorio(db);
        var repo = new SolicitudVacacionesRepositorio(db);
        var pid = (await periodos.AsegurarAsync(inst, persona, [Cerrado(1)]))[0].Id;
        var id = await repo.CrearConDiasAsync(Sol(inst, persona),
            [new DiaVacaciones { InstitucionId = inst, Fecha = new DateOnly(2026, 3, 2), Fraccion = 1, PeriodoId = pid }],
            [Mov(inst, pid, TipoMovimiento.Consumo, 2)], 1);
        Assert.Equal(2m, (await periodos.MovimientosPorPeriodoAsync(inst, persona))[pid].Consumido);

        var s = (await repo.ObtenerAsync(inst, id))!;
        s.Estado = EstadoSolicitud.Cancelada;
        await repo.AnularMovimientosAsync(inst, id, "solicitud_vacaciones_cancelacion", 1);

        var r = await periodos.MovimientosPorPeriodoAsync(inst, persona);
        Assert.Equal(0m, r.TryGetValue(pid, out var v) ? v.Consumido : 0m);
        await using var admin = datos.Admin();
        Assert.True(await admin.MovimientosVacaciones.AllAsync(x => x.SolicitudId != id || x.Anulado));
        Assert.Equal(EstadoSolicitud.Cancelada, (await admin.SolicitudesVacaciones.FirstAsync(x => x.Id == id)).Estado);
        Assert.True(await admin.Bitacora.AnyAsync(x => x.InstitucionId == inst && x.Accion == "solicitud_vacaciones_cancelacion"));
    }
}
