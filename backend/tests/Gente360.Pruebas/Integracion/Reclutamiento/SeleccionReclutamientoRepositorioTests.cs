using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Reclutamiento;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class SeleccionReclutamientoRepositorioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static SeleccionReclutamiento Sel(long inst, string concurso) => new()
    {
        InstitucionId = inst, Concurso = concurso, TipoConcurso = "externo", Resultado = ResultadoSeleccion.Adjudicado,
        FechaCierre = DateTimeOffset.UtcNow, PlazaCodigo = "P-1", Cargo = "Profesional 1",
        EstadoLocal = EstadoLocalSeleccion.Pendiente, Payload = "{\"concurso\":\"" + concurso + "\"}", Recibido = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Seleccion_de_A_no_es_visible_desde_B_y_el_payload_jsonb_viaja()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rec-a1");
        var b = await d.Institucion("rec-b1");
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            await new SeleccionReclutamientoRepositorio(dbA).AgregarAsync(Sel(a, "C-001"), default);

        await using var dbA2 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a });
        var repoA = new SeleccionReclutamientoRepositorio(dbA2);
        var enA = await repoA.ObtenerAsync(a, "C-001", default);
        Assert.NotNull(enA);
        Assert.Contains("C-001", enA!.Payload);
        Assert.Single(await repoA.ListarAsync(a, EstadoLocalSeleccion.Pendiente, default));

        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        // Ni con el filtro explicito de A: RLS lo oculta.
        Assert.Empty(await dbB.SeleccionesReclutamiento.AsNoTracking().ToListAsync());
        Assert.Null(await new SeleccionReclutamientoRepositorio(dbB).ObtenerAsync(a, "C-001", default));
    }

    [Fact]
    public async Task Concurso_es_unico_por_institucion_pero_repetible_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rec-a2");
        var b = await d.Institucion("rec-b2");
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            var repo = new SeleccionReclutamientoRepositorio(dbA);
            await repo.AgregarAsync(Sel(a, "C-900"), default);
        }
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            var repo = new SeleccionReclutamientoRepositorio(dbA);
            await Assert.ThrowsAsync<DbUpdateException>(() => repo.AgregarAsync(Sel(a, "C-900"), default));
        }
        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        await new SeleccionReclutamientoRepositorio(dbB).AgregarAsync(Sel(b, "C-900"), default);
    }

    [Fact]
    public async Task Evento_se_deduplica_por_institucion_y_id()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rec-a3");
        var b = await d.Institucion("rec-b3");
        await using var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a });
        var repoA = new EventoReclutamientoRepositorio(dbA);
        Assert.True(await repoA.RegistrarSiNuevoAsync(a, "evt-1", default));
        Assert.False(await repoA.RegistrarSiNuevoAsync(a, "evt-1", default));
        Assert.True(await repoA.RegistrarSiNuevoAsync(a, "evt-2", default));

        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        Assert.True(await new EventoReclutamientoRepositorio(dbB).RegistrarSiNuevoAsync(b, "evt-1", default));
    }
}
