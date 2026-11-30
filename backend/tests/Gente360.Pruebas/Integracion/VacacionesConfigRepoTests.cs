using Gente360.Dominio.Expediente;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Vacaciones;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Repos de configuracion de vacaciones (programas+tramos, feriados, aprobadores) ejercidos con el rol de la app (RLS real).</summary>
public class VacacionesConfigRepoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static ProgramaVacaciones Programa(long inst, string nombre, params (int Meses, decimal Dias)[] tramos) => new()
    {
        InstitucionId = inst, Nombre = nombre,
        Tramos = [.. tramos.Select(t => new TramoVacaciones { DesdeMeses = t.Meses, DiasHabilesPorAnio = t.Dias })],
    };

    [Fact]
    public async Task Programa_crear_obtener_actualizar_y_desactivar()
    {
        var inst = await new DatosTenant(pg).Institucion("vcr-prog");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new ProgramaVacacionesRepositorio(db);

        var id = await repo.CrearAsync(Programa(inst, "Estandar", (50, 20m), (0, 15m)), 1);
        var p = await repo.ObtenerAsync(inst, id);
        Assert.NotNull(p);
        Assert.Equal([0, 50], p!.Tramos.Select(t => t.DesdeMeses).ToArray());

        var cambio = Programa(inst, "Estandar 2", (12, 18m));
        cambio.Id = id;
        await repo.ActualizarAsync(cambio, 1);
        var p2 = await repo.ObtenerAsync(inst, id);
        Assert.Equal("Estandar 2", p2!.Nombre);
        var unico = Assert.Single(p2.Tramos);
        Assert.Equal(12, unico.DesdeMeses);
        Assert.Equal(18m, unico.DiasHabilesPorAnio);

        Assert.Single(await repo.ListarAsync(inst));
        await repo.DesactivarAsync(inst, id, 1);
        Assert.False((await repo.ObtenerAsync(inst, id))!.Activo);

        await using var admin = new DatosTenant(pg).Admin();
        var acciones = await admin.Bitacora.Where(b => b.InstitucionId == inst && b.Entidad == "programavacaciones").Select(b => b.Accion).ToListAsync();
        Assert.Contains("programa_vacaciones_alta", acciones);
        Assert.Contains("programa_vacaciones_cambio", acciones);
        Assert.Contains("programa_vacaciones_baja", acciones);
    }

    [Fact]
    public async Task Feriados_listan_por_anio_y_fechas_activas_excluyen_desactivados()
    {
        var inst = await new DatosTenant(pg).Institucion("vcr-fer");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new FeriadoRepositorio(db);

        var a = await repo.CrearAsync(new Feriado { InstitucionId = inst, Fecha = new DateOnly(2026, 4, 11), Nombre = "Juan Santamaria" }, 1);
        await repo.CrearAsync(new Feriado { InstitucionId = inst, Fecha = new DateOnly(2026, 12, 25), Nombre = "Navidad" }, 1);
        await repo.CrearAsync(new Feriado { InstitucionId = inst, Fecha = new DateOnly(2027, 1, 1), Nombre = "Anio nuevo" }, 1);

        var de2026 = await repo.ListarAsync(inst, 2026);
        Assert.Equal([new DateOnly(2026, 4, 11), new DateOnly(2026, 12, 25)], de2026.Select(f => f.Fecha).ToArray());
        Assert.Equal(3, (await repo.ListarAsync(inst, null)).Count);
        Assert.Equal(2, (await repo.FechasActivasAsync(inst, 2026, 2026)).Count);

        await repo.DesactivarAsync(inst, a, 1);
        var activas = await repo.FechasActivasAsync(inst, 2026, 2026);
        Assert.Equal([new DateOnly(2026, 12, 25)], activas.ToArray());

        var f = (await repo.ObtenerAsync(inst, a))!;
        f.Nombre = "Cambiado";
        f.Activo = true;
        await repo.ActualizarAsync(f, 1);
        Assert.Equal(3, (await repo.FechasActivasAsync(inst, 2026, 2027)).Count);

        await using var admin = new DatosTenant(pg).Admin();
        var acciones = await admin.Bitacora.Where(b => b.InstitucionId == inst && b.Entidad == "feriado").Select(b => b.Accion).ToListAsync();
        Assert.Contains("feriado_alta", acciones);
        Assert.Contains("feriado_cambio", acciones);
        Assert.Contains("feriado_baja", acciones);
    }

    [Fact]
    public async Task Aprobadores_agregan_listan_y_eliminan()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("vcr-apr");
        var (unidad, persona) = await Sembrar(datos, inst, "apr");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new AprobadorVacacionesRepositorio(db);

        var id = await repo.AgregarAsync(new AprobadorVacaciones { InstitucionId = inst, UnidadId = unidad, PersonaId = persona }, 1);
        Assert.Equal([unidad], (await repo.UnidadesDePersonaAsync(inst, persona)).ToArray());
        Assert.Single(await repo.ListarPorUnidadAsync(inst, unidad));

        await repo.EliminarAsync(inst, id, 1);
        Assert.Empty(await repo.UnidadesDePersonaAsync(inst, persona));
        Assert.Empty(await repo.ListarPorUnidadAsync(inst, unidad));

        await using var admin = datos.Admin();
        var acciones = await admin.Bitacora.Where(b => b.InstitucionId == inst && b.Entidad == "aprobadorvacaciones").Select(b => b.Accion).ToListAsync();
        Assert.Contains("aprobador_vacaciones_alta", acciones);
        Assert.Contains("aprobador_vacaciones_baja", acciones);
    }

    [Fact]
    public async Task Otra_institucion_no_ve_la_configuracion_via_rol_de_app()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("vcr-iso-a");
        var b = await datos.Institucion("vcr-iso-b");
        var (unidad, persona) = await Sembrar(datos, a, "iso");
        long progId;
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            progId = await new ProgramaVacacionesRepositorio(dbA).CrearAsync(Programa(a, "P", (0, 15m)), 1);
            await new FeriadoRepositorio(dbA).CrearAsync(new Feriado { InstitucionId = a, Fecha = new DateOnly(2026, 5, 1), Nombre = "Trabajo" }, 1);
            await new AprobadorVacacionesRepositorio(dbA).AgregarAsync(new AprobadorVacaciones { InstitucionId = a, UnidadId = unidad, PersonaId = persona }, 1);
            Assert.Single(await new AprobadorVacacionesRepositorio(dbA).ListarPorUnidadAsync(a, unidad));
        }

        // Bajo la institucion B el rol de la app (RLS) no ve nada, ni consultando con el id de A.
        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        Assert.Empty(await new AprobadorVacacionesRepositorio(dbB).ListarPorUnidadAsync(a, unidad));
        Assert.Empty(await new AprobadorVacacionesRepositorio(dbB).UnidadesDePersonaAsync(a, persona));
        Assert.Empty(await new FeriadoRepositorio(dbB).ListarAsync(a, 2026));
        Assert.Empty(await new FeriadoRepositorio(dbB).FechasActivasAsync(a, 2026, 2026));
        Assert.Empty(await new ProgramaVacacionesRepositorio(dbB).ListarAsync(a));
        Assert.Null(await new ProgramaVacacionesRepositorio(dbB).ObtenerAsync(a, progId));
        // y directo sobre las tablas, sin filtro de institucion en la consulta
        Assert.Empty(await dbB.AprobadoresVacaciones.ToListAsync());
        Assert.Empty(await dbB.Feriados.ToListAsync());
        Assert.Empty(await dbB.ProgramasVacaciones.ToListAsync());
        Assert.Empty(await dbB.TramosVacaciones.ToListAsync());
    }

    private static async Task<(long Unidad, long Persona)> Sembrar(DatosTenant d, long inst, string sufijo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + sufijo, Nombre = "U" };
        db.Unidades.Add(u);
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "vcr-" + sufijo,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return (u.Id, p.Id);
    }
}
