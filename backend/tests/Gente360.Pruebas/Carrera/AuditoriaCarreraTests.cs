using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Seguridad;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 11: bitacora con valor anterior y nuevo; acciones de carrera acotadas a la institucion.</summary>
public class AuditoriaCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Bitacora_guarda_valor_anterior_y_nuevo()
    {
        var ctx = new ContextoPrueba { InstitucionId = 311 };
        await new BitacoraServicio(new FabricaContextoPrueba(pg, ctx), ctx, new UsuarioActualPrueba())
            .Registrar("carrera_prueba", "reconocimiento_carrera", "7", "{\"sinVencimiento\":false}", "{\"sinVencimiento\":true}");

        await using var db = pg.CrearContextoApp(ctx);
        var fila = Assert.Single(await db.Bitacora.Where(b => b.Accion == "carrera_prueba").ToListAsync());
        Assert.Equal("{\"sinVencimiento\":false}", fila.ValorAnterior);
        Assert.Equal("{\"sinVencimiento\":true}", fila.ValorNuevo);
    }

    [Fact]
    public async Task Accion_de_carrera_fuera_de_alcance_devuelve_no_encontrado()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("aud-a");
        var b = await d.Institucion("aud-b");
        long id;
        await using (var db = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = a, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "1-3333-aud",
                Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2010, 1, 1), FechaBaseAntiguedad = new DateOnly(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            var r = new ReglaCarrera { InstitucionId = a, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2010, 1, 1) };
            db.Personas.Add(p);
            db.ReglasCarrera.Add(r);
            await db.SaveChangesAsync();
            var rec = new ReconocimientoCarrera
            {
                InstitucionId = a, PersonaId = p.Id, AtestadoTipo = "GradoAcademico", AtestadoId = 1, Origen = OrigenReconocimiento.Local,
                Puntos = 6m, Rige = new(2015, 5, 1), ReglaAplicadaId = r.Id, ValorPuntoSnapshot = 1500m, Estado = EstadoReconocimiento.Vigente,
            };
            db.Reconocimientos.Add(rec);
            await db.SaveChangesAsync();
            id = rec.Id;
        }

        await using var db2 = d.Admin();
        var marcador = new MarcadorSinVencimientoCarrera(db2);
        var hoy = new DateOnly(2026, 12, 25);
        var ajeno = await marcador.MarcarAsync(b, id, "R-1", 1, hoy, default);
        Assert.Equal(ResultadoMarcaSinVencimiento.NoEncontrado, ajeno.Resultado);
        var inexistente = await marcador.MarcarAsync(a, long.MaxValue, "R-1", 1, hoy, default);
        Assert.Equal(ResultadoMarcaSinVencimiento.NoEncontrado, inexistente.Resultado);
    }
}
