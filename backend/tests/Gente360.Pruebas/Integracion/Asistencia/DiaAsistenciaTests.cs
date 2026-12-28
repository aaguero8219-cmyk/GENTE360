using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Asistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion.Asistencia;

public class DiaAsistenciaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Sfx() => Guid.NewGuid().ToString("N")[..8];

    private async Task<long> Persona(DatosTenant d, long inst)
    {
        await using var adm = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "da-" + Sfx(),
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        adm.Personas.Add(p);
        await adm.SaveChangesAsync();
        return p.Id;
    }

    private static DiaAsistencia Dia(long inst, long persona, DateOnly fecha, EstadoDia estado = EstadoDia.Completo) => new()
    {
        InstitucionId = inst, PersonaId = persona, Fecha = fecha, Estado = estado, Procesado = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Upsert_crea_y_luego_actualiza_la_misma_fila()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dia-u-" + Sfx());
        var persona = await Persona(d, inst);
        var fecha = new DateOnly(2026, 3, 2);
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await new DiaAsistenciaRepositorio(db).UpsertAsync(inst, Dia(inst, persona, fecha));
        long id1;
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            id1 = (await new DiaAsistenciaRepositorio(db).ObtenerAsync(inst, persona, fecha))!.Id;

        var nuevo = Dia(inst, persona, fecha, EstadoDia.Tardia);
        nuevo.MinutosTarde = 12; nuevo.Justificado = true; nuevo.Cobertura = "Jornada";
        nuevo.HoraEntradaEfectiva = new TimeOnly(8, 12);
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await new DiaAsistenciaRepositorio(db).UpsertAsync(inst, nuevo);

        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var filas = await db.DiasAsistencia.AsNoTracking().Where(x => x.PersonaId == persona && x.Fecha == fecha).ToListAsync();
            var r = Assert.Single(filas);
            Assert.Equal(id1, r.Id);
            Assert.Equal(EstadoDia.Tardia, r.Estado);
            Assert.Equal(12, r.MinutosTarde);
            Assert.True(r.Justificado);
            Assert.Equal("Jornada", r.Cobertura);
            Assert.Equal(new TimeOnly(8, 12), r.HoraEntradaEfectiva);
        }
    }

    [Fact]
    public async Task Rls_no_deja_ver_dias_de_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("dia-ra-" + Sfx());
        var b = await d.Institucion("dia-rb-" + Sfx());
        var pa = await Persona(d, a);
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            await new DiaAsistenciaRepositorio(db).UpsertAsync(a, Dia(a, pa, new DateOnly(2026, 3, 2)));
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
            Assert.Empty(await db.DiasAsistencia.ToListAsync());
    }

    [Fact]
    public async Task DeRango_trae_solo_personas_y_fechas_pedidas_de_la_institucion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dia-r-" + Sfx());
        var p1 = await Persona(d, inst);
        var p2 = await Persona(d, inst);
        var p3 = await Persona(d, inst);
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var repo = new DiaAsistenciaRepositorio(db);
            foreach (var dia in new[] { 1, 2, 3, 4 })
                await repo.UpsertAsync(inst, Dia(inst, p1, new DateOnly(2026, 3, dia)));
            await repo.UpsertAsync(inst, Dia(inst, p2, new DateOnly(2026, 3, 2)));
            await repo.UpsertAsync(inst, Dia(inst, p3, new DateOnly(2026, 3, 2)));
        }
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var r = await new DiaAsistenciaRepositorio(db).DeRangoAsync(inst, [p1, p2], new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 3));
            Assert.Equal(3, r.Count); // p1: 2 y 3 (ambos extremos incluidos); p2: 2; p3 excluida
            Assert.DoesNotContain(r, x => x.PersonaId == p3);
            Assert.DoesNotContain(r, x => x.Fecha == new DateOnly(2026, 3, 1) || x.Fecha == new DateOnly(2026, 3, 4));
        }
    }
}
