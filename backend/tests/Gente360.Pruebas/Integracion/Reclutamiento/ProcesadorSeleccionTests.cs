using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Reclutamiento;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class ProcesadorSeleccionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static SeleccionadoRs Dto(string concurso, string resultado = "adjudicado", string cargo = "Profesional 1") =>
        new(concurso, "externo", resultado, "2026-12-20T03:44:08Z", null, resultado == "desierto" ? "sin elegibles" : null,
            new SeleccionadoPlazaRs("P-1", cargo, null, null, null, null, null),
            new SeleccionadoPersonaRs("CAND-1", "Ana Mora", "1-1111-1111", null, null, null, null, null, null),
            90.4m, null, null);

    private ProcesadorSeleccion Crear(Gente360.Infraestructura.Persistencia.Gente360DbContext db) =>
        new(new SeleccionReclutamientoRepositorio(db), TimeProvider.System);

    [Fact]
    public async Task Adjudicado_nuevo_crea_Pendiente_con_payload_crudo_y_reentrega_actualiza_sin_duplicar()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("proc-1");
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await Crear(db).ProcesarAsync("C-1", inst, Dto("C-1"), "{\"v\":1}", default);
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await Crear(db).ProcesarAsync("C-1", inst, Dto("C-1", cargo: "Profesional 2"), "{\"v\":2}", default);

        await using var chk = d.Admin();
        var s = await chk.SeleccionesReclutamiento.AsNoTracking().SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal(EstadoLocalSeleccion.Pendiente, s.EstadoLocal);
        Assert.Equal("Profesional 2", s.Cargo);
        Assert.Contains("\"v\"", s.Payload);
        Assert.Contains("2", s.Payload);
        Assert.Equal("CAND-1", s.IdCandidato);
        Assert.Equal(90, s.Puntaje);
    }

    [Fact]
    public async Task Fila_terminal_Nombrado_no_se_pisa_en_reentrega()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("proc-2");
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await Crear(db).ProcesarAsync("C-2", inst, Dto("C-2"), "{\"v\":1}", default);
        await using (var adm = d.Admin())
        {
            var s = await adm.SeleccionesReclutamiento.SingleAsync(x => x.InstitucionId == inst);
            s.EstadoLocal = EstadoLocalSeleccion.Nombrado;
            await adm.SaveChangesAsync();
        }
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await Crear(db).ProcesarAsync("C-2", inst, Dto("C-2", cargo: "OTRO"), "{\"v\":99}", default);

        await using var chk = d.Admin();
        var r = await chk.SeleccionesReclutamiento.AsNoTracking().SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal(EstadoLocalSeleccion.Nombrado, r.EstadoLocal);
        Assert.Equal("Profesional 1", r.Cargo);
        Assert.Contains("1", r.Payload);
        Assert.DoesNotContain("99", r.Payload);
    }
}
