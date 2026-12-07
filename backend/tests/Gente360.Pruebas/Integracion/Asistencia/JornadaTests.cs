using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Asistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion.Asistencia;

public class JornadaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static Jornada NuevaJornada(string codigo) =>
        new() { Nombre = "Jornada " + codigo, Codigo = codigo, ToleranciaEntradaMinutos = 10, ToleranciaSalidaMinutos = 5, Activo = true };

    private static List<JornadaDia> Dias() =>
    [
        .. Enum.GetValues<DiaSemana>().Select(d => new JornadaDia
        {
            DiaSemana = d, EsLaborable = d <= DiaSemana.Viernes,
            HoraEntrada = new TimeOnly(8, 0), HoraSalida = new TimeOnly(16, 30),
            InicioAlmuerzo = new TimeOnly(12, 0), FinAlmuerzo = new TimeOnly(13, 0),
        }),
    ];

    private static async Task<long> Persona(DatosTenant d, long inst, string cedula)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    [Fact]
    public async Task Jornada_y_JornadaDia_respetan_RLS_entre_instituciones()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("jor-a-" + Guid.NewGuid().ToString("N")[..8]);
        var b = await datos.Institucion("jor-b-" + Guid.NewGuid().ToString("N")[..8]);

        var ctxA = new ContextoPrueba { InstitucionId = a };
        await using (var db = pg.CrearContextoApp(ctxA))
        {
            var (res, j) = await new JornadaRepositorio(db).CrearAsync(a, NuevaJornada("DIURNA"), Dias());
            Assert.Equal(ResultadoJornada.Ok, res);
            Assert.NotNull(j);
        }

        await using (var db = pg.CrearContextoApp(ctxA))
        {
            Assert.Single(await db.Jornadas.ToListAsync());
            Assert.Equal(7, await db.JornadaDias.CountAsync());
        }

        var ctxB = new ContextoPrueba { InstitucionId = b };
        await using (var db = pg.CrearContextoApp(ctxB))
        {
            Assert.Empty(await db.Jornadas.ToListAsync());
            Assert.Empty(await db.JornadaDias.ToListAsync());
            Assert.Empty(await new JornadaRepositorio(db).ListarAsync(b));
        }
    }

    [Fact]
    public async Task AsignacionJornada_vigente_resuelve_por_fecha()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("jor-v-" + Guid.NewGuid().ToString("N")[..8]);
        var persona = await Persona(datos, inst, "av-" + Guid.NewGuid().ToString("N")[..8]);
        var ctx = new ContextoPrueba { InstitucionId = inst };

        long jornadaId;
        await using (var db = pg.CrearContextoApp(ctx))
            jornadaId = (await new JornadaRepositorio(db).CrearAsync(inst, NuevaJornada("DIURNA"), Dias())).Item2!.Id;

        await using (var db = pg.CrearContextoApp(ctx))
        {
            var (res, _) = await new AsignacionJornadaRepositorio(db).AsignarAsync(inst,
                new AsignacionJornada { PersonaId = persona, JornadaId = jornadaId, VigenciaDesde = new DateOnly(2026, 1, 1) });
            Assert.Equal(ResultadoAsignacion.Ok, res);
        }

        await using (var db = pg.CrearContextoApp(ctx))
        {
            var repo = new AsignacionJornadaRepositorio(db);
            var v = await repo.VigenteAsync(inst, persona, new DateOnly(2026, 3, 10));
            Assert.NotNull(v);
            Assert.Equal(jornadaId, v.JornadaId);
            Assert.Null(await repo.VigenteAsync(inst, persona, new DateOnly(2025, 12, 31)));
        }
    }

    [Fact]
    public async Task AsignacionJornada_no_permite_dos_vigentes_el_mismo_dia()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("jor-s-" + Guid.NewGuid().ToString("N")[..8]);
        var persona = await Persona(datos, inst, "as-" + Guid.NewGuid().ToString("N")[..8]);
        var ctx = new ContextoPrueba { InstitucionId = inst };

        long jornadaId;
        await using (var db = pg.CrearContextoApp(ctx))
            jornadaId = (await new JornadaRepositorio(db).CrearAsync(inst, NuevaJornada("DIURNA"), Dias())).Item2!.Id;

        AsignacionJornada Nueva(DateOnly desde, DateOnly? hasta) =>
            new() { PersonaId = persona, JornadaId = jornadaId, VigenciaDesde = desde, VigenciaHasta = hasta };

        await using (var db = pg.CrearContextoApp(ctx))
            Assert.Equal(ResultadoAsignacion.Ok, (await new AsignacionJornadaRepositorio(db).AsignarAsync(inst, Nueva(new(2026, 1, 1), null))).Item1);

        // solapa con la abierta
        await using (var db = pg.CrearContextoApp(ctx))
            Assert.Equal(ResultadoAsignacion.Solapada, (await new AsignacionJornadaRepositorio(db).AsignarAsync(inst, Nueva(new(2026, 6, 1), new(2026, 7, 1)))).Item1);

        // la restriccion de exclusion de la BD respalda la regla aun sin la validacion de servicio
        await using (var db = pg.CrearContextoApp(ctx))
        {
            db.AsignacionesJornada.Add(new AsignacionJornada
            {
                InstitucionId = inst, PersonaId = persona, JornadaId = jornadaId, VigenciaDesde = new DateOnly(2026, 6, 1), VigenciaHasta = new DateOnly(2026, 7, 1),
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // rango invalido y rango anterior no solapado (cerrado en la fecha de inicio de la abierta: semiabierto)
        await using (var db = pg.CrearContextoApp(ctx))
            Assert.Equal(ResultadoAsignacion.RangoInvalido, (await new AsignacionJornadaRepositorio(db).AsignarAsync(inst, Nueva(new(2026, 8, 1), new(2026, 8, 1)))).Item1);
        await using (var db = pg.CrearContextoApp(ctx))
            Assert.Equal(ResultadoAsignacion.Ok, (await new AsignacionJornadaRepositorio(db).AsignarAsync(inst, Nueva(new(2025, 1, 1), new(2026, 1, 1)))).Item1);
    }
}
