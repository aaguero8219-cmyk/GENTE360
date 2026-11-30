using Gente360.Dominio.Expediente;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Vacaciones;

namespace Gente360.Pruebas.Integracion;

/// <summary>Saldo de vacaciones = devengo del programa al corte menos lo reservado (Solicitada + Aprobada).</summary>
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

    private static SaldoVacacionesServicio Servicio(Gente360.Infraestructura.Persistencia.Gente360DbContext db, SolicitudVacacionesRepositorio solicitudes) =>
        new(new PersonaRepositorio(db), new PeriodoNoComputableRepositorio(db), new ProgramaVacacionesRepositorio(db), solicitudes);

    [Fact]
    public async Task Devengado_al_corte_menos_reservado()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("sal-ok");
        var persona = await SembrarPersona(datos, inst, "ok", true);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var solicitudes = new SolicitudVacacionesRepositorio(db);
        var servicio = Servicio(db, solicitudes);
        var corte = new DateOnly(2023, 4, 1); // 3 anios y 3 meses: 3*10 + 10*3/12 = 32.5

        var sin = await servicio.CalcularAsync(inst, persona, corte);
        Assert.Equal(new SaldoVacaciones(32.5m, 0, 32.5m, true), sin);

        await solicitudes.CrearAsync(new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = persona, FechaDesde = new DateOnly(2023, 5, 1), FechaHasta = new DateOnly(2023, 5, 5),
            DiasHabiles = 5, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        }, 1);
        var con = await servicio.CalcularAsync(inst, persona, corte);
        Assert.Equal(new SaldoVacaciones(32.5m, 5, 27.5m, true), con);
    }

    [Fact]
    public async Task Sin_programa_disponible_es_cero_aunque_haya_reserva()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("sal-sin");
        var persona = await SembrarPersona(datos, inst, "sin", false);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var solicitudes = new SolicitudVacacionesRepositorio(db);
        await solicitudes.CrearAsync(new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = persona, FechaDesde = new DateOnly(2023, 5, 1), FechaHasta = new DateOnly(2023, 5, 2),
            DiasHabiles = 2, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        }, 1);

        var saldo = await Servicio(db, solicitudes).CalcularAsync(inst, persona, new DateOnly(2023, 4, 1));
        Assert.Equal(new SaldoVacaciones(0m, 2, 0m, false), saldo);
    }
}
