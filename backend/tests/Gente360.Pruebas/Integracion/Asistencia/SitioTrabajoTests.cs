using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Asistencia;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion.Asistencia;

public class SitioTrabajoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Sfx() => Guid.NewGuid().ToString("N")[..8];

    private static SitioTrabajo Sitio(string nombre) => new() { Nombre = nombre, Latitud = 9.93, Longitud = -84.08, RadioMetros = 150, Activo = true };

    private static async Task<long> Persona(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "st-" + Sfx(),
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Unidad(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + Sfx(), Nombre = "Unidad", Activo = true };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    [Fact]
    public async Task Crea_y_lista_sitios_de_su_institucion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sit-a-" + Sfx());
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new SitioTrabajoRepositorio(db);
        var s = await repo.CrearAsync(inst, Sitio("Sede"));
        Assert.True(s.Id > 0);
        Assert.Contains(await repo.ListarAsync(inst), x => x.Nombre == "Sede");
        Assert.True(await repo.ActualizarAsync(inst, s.Id, "Sede 2", 1, 2, 300, false));
        Assert.Equal(300, (await repo.ObtenerAsync(inst, s.Id))!.RadioMetros);
        Assert.False(await repo.ActualizarAsync(inst, s.Id + 9999, "x", 0, 0, 1, true));
    }

    [Fact]
    public async Task Resolutor_prefiere_override_de_persona_sobre_el_de_unidad()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sit-r-" + Sfx());
        var persona = await Persona(d, inst);
        var unidad = await Unidad(d, inst);
        var ctx = new ContextoPrueba { InstitucionId = inst };
        await using var db = pg.CrearContextoApp(ctx);
        var sitios = new SitioTrabajoRepositorio(db);
        var asig = new AsignacionSitioRepositorio(db);
        var sUnidad = await sitios.CrearAsync(inst, Sitio("DeUnidad"));
        var sPersona = await sitios.CrearAsync(inst, Sitio("DePersona"));
        var f = new DateOnly(2026, 3, 10);
        await asig.AsignarAsync(inst, new AsignacionSitio { SitioTrabajoId = sUnidad.Id, UnidadId = unidad, VigenciaDesde = new DateOnly(2026, 1, 1) });
        var resolutor = new ResolutorSitio(db, asig);
        Assert.Equal(sUnidad.Id, (await resolutor.SitioEfectivoAsync(inst, persona, unidad, f))!.Id);

        await asig.AsignarAsync(inst, new AsignacionSitio { SitioTrabajoId = sPersona.Id, PersonaId = persona, VigenciaDesde = new DateOnly(2026, 3, 1), VigenciaHasta = new DateOnly(2026, 4, 1) });
        Assert.Equal(sPersona.Id, (await resolutor.SitioEfectivoAsync(inst, persona, unidad, f))!.Id);
        // Fuera de la vigencia del override (Hasta exclusivo) vuelve al de la unidad.
        Assert.Equal(sUnidad.Id, (await resolutor.SitioEfectivoAsync(inst, persona, unidad, new DateOnly(2026, 4, 1)))!.Id);
        await Assert.ThrowsAsync<ArgumentException>(() => asig.AsignarAsync(inst, new AsignacionSitio { SitioTrabajoId = sUnidad.Id, VigenciaDesde = f }));
    }

    [Fact]
    public async Task Resolutor_devuelve_null_cuando_no_hay_asignacion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sit-n-" + Sfx());
        var persona = await Persona(d, inst);
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var resolutor = new ResolutorSitio(db, new AsignacionSitioRepositorio(db));
        Assert.Null(await resolutor.SitioEfectivoAsync(inst, persona, null, new DateOnly(2026, 3, 10)));
    }

    [Fact]
    public async Task Rls_no_deja_ver_sitios_de_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("sit-ra-" + Sfx());
        var b = await d.Institucion("sit-rb-" + Sfx());
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            await new SitioTrabajoRepositorio(db).CrearAsync(a, Sitio("Solo A"));
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
        {
            Assert.Empty(await db.SitiosTrabajo.ToListAsync());
            Assert.Empty(await new SitioTrabajoRepositorio(db).ListarAsync(b));
        }
    }
}
