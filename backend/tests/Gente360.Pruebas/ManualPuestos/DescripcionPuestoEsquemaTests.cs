using Gente360.Dominio.Catalogos;
using Gente360.Dominio.ManualPuestos;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Gente360.Pruebas.Integracion;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>Esquema del Manual de Puestos (Inc 26): unicidad de Vigente/abierta por clase, cascada de items y RLS.</summary>
public class DescripcionPuestoEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static DescripcionPuesto Nueva(long inst, long clase, int version, EstadoDescripcionPuesto estado) => new()
    {
        InstitucionId = inst, ClasePuestoId = clase, Version = version, Estado = estado, CodigoClase = "C",
        Proposito = "p", ResultadosEsperados = "r", ImpactoGestion = "i", RelacionesTrabajo = "t",
        ActivosEquipoMateriales = "a", IndependenciaFuncional = "f", MedioAmbiente = "m", PersonalACargo = "0",
        CreadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
    };

    private static async Task<long> SembrarClase(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var c = new ClasePuesto { InstitucionId = inst, Codigo = codigo, Nombre = codigo };
        db.ClasesPuesto.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    private static async Task<bool> ViolaUnico(DatosTenant d, params DescripcionPuesto[] filas)
    {
        await using var db = d.Admin();
        db.DescripcionesPuesto.AddRange(filas);
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        return ex.InnerException is PostgresException { SqlState: "23505" };
    }

    [Fact]
    public async Task Dos_vigentes_de_la_misma_clase_violan_el_indice()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("mp-vig");
        var c = await SembrarClase(d, i, "VIG1");
        Assert.True(await ViolaUnico(d, Nueva(i, c, 1, EstadoDescripcionPuesto.Vigente), Nueva(i, c, 2, EstadoDescripcionPuesto.Vigente)));
    }

    [Fact]
    public async Task Dos_abiertas_de_la_misma_clase_violan_el_indice()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("mp-abi");
        var c = await SembrarClase(d, i, "ABI1");
        Assert.True(await ViolaUnico(d, Nueva(i, c, 1, EstadoDescripcionPuesto.Borrador), Nueva(i, c, 2, EstadoDescripcionPuesto.Pendiente)));
    }

    [Fact]
    public async Task Una_vigente_mas_una_abierta_mas_historicas_son_validas()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("mp-ok");
        var c = await SembrarClase(d, i, "OK1");
        await using var db = d.Admin();
        db.DescripcionesPuesto.AddRange(
            Nueva(i, c, 1, EstadoDescripcionPuesto.Inhabilitada), Nueva(i, c, 2, EstadoDescripcionPuesto.Inhabilitada),
            Nueva(i, c, 3, EstadoDescripcionPuesto.Vigente), Nueva(i, c, 4, EstadoDescripcionPuesto.Borrador));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Borrar_la_descripcion_borra_sus_items()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("mp-cas");
        var c = await SembrarClase(d, i, "CAS1");
        long id;
        await using (var db = d.Admin())
        {
            var dp = Nueva(i, c, 1, EstadoDescripcionPuesto.Borrador);
            db.DescripcionesPuesto.Add(dp);
            await db.SaveChangesAsync();
            id = dp.Id;
            db.ItemsDescripcionPuesto.Add(new ItemDescripcionPuesto { InstitucionId = i, DescripcionPuestoId = id, Tipo = TipoItemDescripcion.Legal, Orden = 1, Texto = "x" });
            await db.SaveChangesAsync();
        }
        await using (var db = d.Admin())
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM descripcion_puesto WHERE id = {id}");
            Assert.Equal(0, await db.ItemsDescripcionPuesto.CountAsync(x => x.DescripcionPuestoId == id));
        }
    }

    [Fact]
    public async Task Rls_aisla_descripcion_e_items_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("mp-rls-a");
        var b = await d.Institucion("mp-rls-b");
        var ca = await SembrarClase(d, a, "RLSA");
        var cb = await SembrarClase(d, b, "RLSB");
        await using (var db = d.Admin())
        {
            foreach (var (inst, cl) in new[] { (a, ca), (b, cb) })
            {
                var dp = Nueva(inst, cl, 1, EstadoDescripcionPuesto.Borrador);
                db.DescripcionesPuesto.Add(dp);
                await db.SaveChangesAsync();
                db.ItemsDescripcionPuesto.Add(new ItemDescripcionPuesto { InstitucionId = inst, DescripcionPuestoId = dp.Id, Tipo = TipoItemDescripcion.Otro, Orden = 1, Texto = "x" });
                await db.SaveChangesAsync();
            }
        }
        foreach (var tabla in new[] { "descripcion_puesto", "item_descripcion_puesto" })
        {
            Assert.Equal(1, await ContarComoApp(a, tabla));
            Assert.Equal(1, await ContarComoApp(b, tabla));
        }
    }

    private async Task<int> ContarComoApp(long inst, string tabla)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
        {
            set.Parameters.AddWithValue("i", inst.ToString());
            await set.ExecuteScalarAsync();
        }
        await using var cmd = new NpgsqlCommand($"SELECT count(*)::int FROM {tabla}", cn);
        return (int)(await cmd.ExecuteScalarAsync())!;
    }
}
