using Gente360.Dominio.Constancias;
using Gente360.Infraestructura.Constancias;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// No-fuga a nivel de repositorio: una constancia emitida en la institucion A no se ve desde el contexto de la
/// institucion B por <c>ListarDePersonaAsync</c> ni <c>ObtenerAsync</c>, ni pidiendo con los ids de A (RLS + filtro
/// explicito por InstitucionId, doble barrera). Los ids de A son reales (sembrados en A); el control positivo
/// confirma que A SI ve lo suyo, por lo que el vacio desde B es aislamiento y no un fallo del harness.
/// </summary>
public class ConstanciasNoFugaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Emision = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private Gente360DbContext App(long? inst) => pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    [Fact]
    public async Task Institucion_B_no_ve_las_constancias_de_A_por_los_repos()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("cnf-a");
        var b = await d.Institucion("cnf-b");
        var pa = await VacSiembra.Persona(d, a, "cnf-a", null, conPrograma: false);

        long idA;
        var codA = "cod-" + Guid.NewGuid().ToString("N");
        await using (var dbA = App(a))
        {
            var repoA = new ConstanciaRepositorio(dbA);
            var c = new ConstanciaEmitida
            {
                InstitucionId = a, PersonaId = pa, Tipo = TipoConstancia.Laboral, Codigo = codA,
                HuellaSha256 = "h", ReferenciaObjeto = "obj", ContenidoSnapshotJson = "{}",
                Estado = EstadoConstancia.Vigente, EmitidoPor = 1, FechaEmision = Emision,
            };
            var v = new VerificacionConstancia
            {
                Codigo = codA, InstitucionId = a, InstitucionNombre = "A", PersonaNombre = "N A",
                Tipo = TipoConstancia.Laboral, FechaEmision = DateOnly.FromDateTime(Emision.UtcDateTime), HuellaSha256 = "h", Vigente = true,
            };
            var r = await repoA.CrearAsync(c, v, 1);
            idA = r.Id;

            // Control positivo: A si ve lo suyo.
            Assert.Single(await repoA.ListarDePersonaAsync(a, pa));
            Assert.NotNull(await repoA.ObtenerAsync(a, idA));
        }

        // Desde B no se ve la constancia de A: ni pidiendo con la institucion de B ni colando la de A en el contexto de B.
        await using var dbB = App(b);
        var repoB = new ConstanciaRepositorio(dbB);
        Assert.Empty(await repoB.ListarDePersonaAsync(b, pa));
        Assert.Empty(await repoB.ListarDePersonaAsync(a, pa));
        Assert.Null(await repoB.ObtenerAsync(b, idA));
        Assert.Null(await repoB.ObtenerAsync(a, idA));

        // La fila de A sigue intacta (vista por admin).
        await using var admin = d.Admin();
        Assert.Equal(1, await admin.ConstanciasEmitidas.CountAsync(x => x.InstitucionId == a));
        Assert.Equal(0, await admin.ConstanciasEmitidas.CountAsync(x => x.InstitucionId == b));
    }
}
