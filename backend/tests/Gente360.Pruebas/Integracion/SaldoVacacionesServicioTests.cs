using Gente360.Dominio.Expediente;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Saldo de vacaciones por periodos acumulados (devengado - consumido + reintegrado).</summary>
public class SaldoVacacionesServicioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string sufijo, bool conPrograma)
    {
        await using var db = d.Admin();
        long? programaId = null;
        if (conPrograma)
        {
            var prog = new ProgramaVacaciones { InstitucionId = inst, Nombre = "P" };
            prog.Tramos.Add(new TramoVacaciones { InstitucionId = inst, DesdeMeses = 0, DiasHabilesPorAnio = 10 });
            prog.Tramos.Add(new TramoVacaciones { InstitucionId = inst, DesdeMeses = 60, DiasHabilesPorAnio = 12 });
            db.ProgramasVacaciones.Add(prog);
            await db.SaveChangesAsync();
            programaId = prog.Id;
        }
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "sal-" + sufijo,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo, ProgramaVacacionesId = programaId,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static SaldoVacacionesServicio Servicio(Gente360.Infraestructura.Persistencia.Gente360DbContext db) =>
        new(new PersonaRepositorio(db), new PeriodoNoComputableRepositorio(db), new ProgramaVacacionesRepositorio(db), new PeriodoVacacionesRepositorio(db));

    [Fact]
    public async Task Devengado_al_corte_por_periodos()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("sal-ok");
        var persona = await SembrarPersona(datos, inst, "ok", true);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var corte = new DateOnly(2023, 4, 1); // 3 anios y 3 meses: 3*10 + 10*3/12 = 32.5

        var saldo = await Servicio(db).CalcularAsync(inst, persona, corte);

        Assert.True(saldo.TienePrograma);
        Assert.Equal(32.5m, saldo.TotalDisponible);
        Assert.Equal(32.5m, saldo.Periodos.Sum(p => p.Devengado));
    }

    [Fact]
    public async Task Saldo_por_periodos_tras_consumo()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("sal-per");
        var persona = await SembrarPersona(datos, inst, "per", true);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var servicio = Servicio(db);
        var corte = new DateOnly(2023, 4, 1);

        var antes = await servicio.CalcularAsync(inst, persona, corte);
        Assert.Equal(4, antes.Periodos.Count);
        Assert.Equal(32.5m, antes.TotalDisponible);
        Assert.Equal(2.5m, antes.Periodos[3].Devengado);
        Assert.False(antes.Periodos[3].Cerrado);

        var periodo1 = await db.PeriodosVacaciones.SingleAsync(x => x.PersonaId == persona && x.AnioOrdinal == 1);
        var solicitud = new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = persona, FechaDesde = new DateOnly(2023, 5, 1), FechaHasta = new DateOnly(2023, 5, 5),
            DiasHabiles = 5, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        };
        await new SolicitudVacacionesRepositorio(db).CrearAsync(solicitud, 1);
        db.MovimientosVacaciones.Add(new MovimientoVacaciones
        {
            InstitucionId = inst, PeriodoId = periodo1.Id, SolicitudId = solicitud.Id, Tipo = TipoMovimiento.Consumo, Dias = 5m,
            Fecha = DateTimeOffset.UtcNow, CreadoPor = 1,
        });
        await db.SaveChangesAsync();

        var despues = await servicio.CalcularAsync(inst, persona, corte);
        Assert.Equal(27.5m, despues.TotalDisponible);
        Assert.Equal(5m, despues.Periodos[0].Consumido);
        Assert.Equal(5m, despues.Periodos[0].Disponible);
    }

    [Fact]
    public async Task Sin_programa_lista_vacia()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("sal-sin");
        var persona = await SembrarPersona(datos, inst, "sin", false);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

        var saldo = await Servicio(db).CalcularAsync(inst, persona, new DateOnly(2023, 4, 1));

        Assert.Empty(saldo.Periodos);
        Assert.Equal(0m, saldo.TotalDisponible);
        Assert.False(saldo.TienePrograma);
    }
}
