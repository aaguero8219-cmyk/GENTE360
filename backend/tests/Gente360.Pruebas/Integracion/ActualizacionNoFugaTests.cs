using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Actualizaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Expediente;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// No-fuga a nivel de repo: la institucion B no ve las solicitudes de actualizacion de A por ninguna via
/// (ObtenerAsync/ListarDePersonaAsync/HayPendienteAsync/BandejaAsync). Los ids de A son reales (sembrados en A):
/// la prueba ejerce el cruce de instituciones bajo el rol de app (RLS real), no ids inexistentes.
/// </summary>
public class ActualizacionNoFugaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<(long Unidad, long Persona)> Sembrar(DatosTenant d, long inst, string sufijo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + sufijo, Nombre = "U" + sufijo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "anf-" + sufijo,
            Nombre = "Ana", PrimerApellido = "Mora", Estado = EstadoPersona.Activo, UnidadId = u.Id,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return (u.Id, p.Id);
    }

    [Fact]
    public async Task Otra_institucion_no_ve_las_solicitudes_via_rol_de_app()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("anf-a");
        var b = await datos.Institucion("anf-b");
        var (unidad, persona) = await Sembrar(datos, a, "iso");

        long id;
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            var repoA = new SolicitudActualizacionRepositorio(dbA);
            var s = new SolicitudActualizacionDatos
            {
                InstitucionId = a, PersonaId = persona, CambiosJson = "{\"Nombre\":\"X\"}", ValoresAnterioresJson = "{}",
                SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
            };
            await repoA.CrearAsync(s, 1);
            id = s.Id;
            // Control positivo: A SI ve lo suyo, por lo que un vacio/null sobre A desde B es aislamiento y no un fallo del harness.
            Assert.NotNull(await repoA.ObtenerAsync(a, id));
            Assert.True(await repoA.HayPendienteAsync(a, persona));
            Assert.Single((await repoA.BandejaAsync(a, AlcanceVisible.Total, 1, 20)).Items);
        }

        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        var repoB = new SolicitudActualizacionRepositorio(dbB);
        Assert.Null(await repoB.ObtenerAsync(a, id));
        Assert.Empty(await repoB.ListarDePersonaAsync(a, persona));
        Assert.False(await repoB.HayPendienteAsync(a, persona));
        Assert.Empty((await repoB.BandejaAsync(a, AlcanceVisible.Total, 1, 20)).Items);
        Assert.Empty((await repoB.BandejaAsync(a, new AlcanceVisible(new HashSet<long> { unidad }), 1, 20)).Items);
        Assert.Empty(await dbB.SolicitudesActualizacionDatos.ToListAsync());
    }
}
