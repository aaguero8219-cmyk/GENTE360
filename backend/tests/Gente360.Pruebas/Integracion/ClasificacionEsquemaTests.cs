using Gente360.Dominio.Catalogos;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class ClasificacionEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Desde = new(2026, 1, 1);

    private static async Task Sembrar(DatosTenant d, long inst, string cod)
    {
        await using var db = d.Admin();
        var cat = new CategoriaSalarial
        {
            InstitucionId = inst, CodigoCategoria = cod, Tipo = TipoCategoriaSalarial.BaseMasPluses,
            SalarioBase = 500000m, VigenteDesde = Desde,
        };
        var clase = new ClasePuesto
        {
            InstitucionId = inst, Codigo = cod, Nombre = "Profesional", Estrato = "Profesional",
            Regimen = RegimenClasificacion.ServicioCivil, VigenteDesde = Desde,
        };
        db.CategoriasSalariales.Add(cat);
        db.ClasesPuesto.Add(clase);
        await db.SaveChangesAsync();
        db.EspecialidadesPuesto.Add(new EspecialidadPuesto
        {
            InstitucionId = inst, Codigo = cod, Nombre = "Informatica", ClaseDePuestoId = clase.Id, VigenteDesde = Desde,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Catalogos_de_clasificacion_aislados_por_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("cl-iso-a");
        var b = await d.Institucion("cl-iso-b");
        await Sembrar(d, a, "X1");
        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
        {
            Assert.Empty(await dbB.ClasesPuesto.ToListAsync());
            Assert.Empty(await dbB.EspecialidadesPuesto.ToListAsync());
            Assert.Empty(await dbB.CategoriasSalariales.ToListAsync());
        }
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            Assert.Single(await dbA.ClasesPuesto.ToListAsync());
            Assert.Single(await dbA.EspecialidadesPuesto.ToListAsync());
            Assert.Single(await dbA.CategoriasSalariales.ToListAsync());
        }
    }

    [Fact]
    public async Task Codigo_duplicado_en_misma_institucion_viola_unicidad()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("cl-uq-a");
        await Sembrar(d, a, "U1");
        await Assert.ThrowsAsync<DbUpdateException>(() => Sembrar(d, a, "U1"));
        // Mismo codigo en otra institucion si es valido.
        var b = await d.Institucion("cl-uq-b");
        await Sembrar(d, b, "U1");
    }
}
