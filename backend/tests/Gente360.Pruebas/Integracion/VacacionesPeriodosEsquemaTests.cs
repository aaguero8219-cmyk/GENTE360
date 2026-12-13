using Gente360.Dominio.Expediente;
using Gente360.Dominio.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class VacacionesPeriodosEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Persiste_dia_con_fraccion_media()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("vacper-a");
        long solicitudId, periodoId;
        await using (var admin = datos.Admin())
        {
            var persona = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "vper-1",
                Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            admin.Personas.Add(persona);
            await admin.SaveChangesAsync();

            var periodo = new PeriodoVacaciones
            {
                InstitucionId = inst, PersonaId = persona.Id, AnioOrdinal = 1,
                FechaInicio = new DateOnly(2020, 1, 1), FechaFin = new DateOnly(2020, 12, 31), Devengado = 10m,
            };
            var solicitud = new SolicitudVacaciones
            {
                InstitucionId = inst, PersonaId = persona.Id, FechaDesde = new DateOnly(2023, 5, 1), FechaHasta = new DateOnly(2023, 5, 2),
                DiasHabiles = 1.5m, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
            };
            admin.PeriodosVacaciones.Add(periodo);
            admin.SolicitudesVacaciones.Add(solicitud);
            await admin.SaveChangesAsync();
            periodoId = periodo.Id;
            solicitudId = solicitud.Id;

            admin.DiasVacaciones.Add(new DiaVacaciones
            {
                InstitucionId = inst, SolicitudId = solicitudId, Fecha = new DateOnly(2023, 5, 1), Fraccion = 0.5m, PeriodoId = periodoId,
            });
            await admin.SaveChangesAsync();
        }

        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var dia = await db.DiasVacaciones.SingleAsync();
        Assert.Equal(0.5m, dia.Fraccion);
        var sol = await db.SolicitudesVacaciones.SingleAsync(s => s.Id == solicitudId);
        Assert.Equal(1.5m, sol.DiasHabiles);
        Assert.Equal(TipoBoleta.Madre, sol.Tipo);
    }

    [Fact]
    public async Task Permisos_colectiva_sembrados()
    {
        await using var admin = new DatosTenant(pg).Admin();
        Assert.True(await admin.Permisos.AnyAsync(p => p.Recurso == "vacaciones" && p.Accion == "colectiva.generar"));
        Assert.True(await admin.Permisos.AnyAsync(p => p.Recurso == "vacaciones" && p.Accion == "colectiva.aprobar"));
    }
}
