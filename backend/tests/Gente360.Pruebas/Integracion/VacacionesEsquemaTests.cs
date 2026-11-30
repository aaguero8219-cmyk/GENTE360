using Gente360.Dominio.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class VacacionesEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Rls_aisla_programas_tramos_y_feriados_por_institucion()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("vac-a");
        var b = await datos.Institucion("vac-b");
        await using (var admin = datos.Admin())
        {
            var prog = new ProgramaVacaciones { InstitucionId = a, Nombre = "Estandar" };
            prog.Tramos.Add(new TramoVacaciones { InstitucionId = a, DesdeMeses = 0, DiasHabilesPorAnio = 12 });
            prog.Tramos.Add(new TramoVacaciones { InstitucionId = a, DesdeMeses = 60, DiasHabilesPorAnio = 15 });
            admin.ProgramasVacaciones.Add(prog);
            admin.Feriados.Add(new Feriado { InstitucionId = a, Fecha = new DateOnly(2027, 1, 1), Nombre = "Anio Nuevo" });
            await admin.SaveChangesAsync();
        }

        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
        {
            Assert.Empty(await dbB.ProgramasVacaciones.ToListAsync());
            Assert.Empty(await dbB.TramosVacaciones.ToListAsync());
            Assert.Empty(await dbB.Feriados.ToListAsync());
        }

        await using var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a });
        Assert.Single(await dbA.ProgramasVacaciones.ToListAsync());
        Assert.Equal(2, await dbA.TramosVacaciones.CountAsync());
        Assert.Single(await dbA.Feriados.ToListAsync());
    }

    [Fact]
    public async Task Existen_los_permisos_de_vacaciones()
    {
        await using var admin = new DatosTenant(pg).Admin();
        Assert.True(await admin.Permisos.AnyAsync(p => p.Recurso == "vacaciones" && p.Accion == "aprobar"));
        Assert.True(await admin.Permisos.AnyAsync(p => p.Recurso == "vacaciones" && p.Accion == "configurar"));
    }
}
