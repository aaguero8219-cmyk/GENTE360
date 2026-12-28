using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

public class EsquemaPlanillaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<object?> Escalar(string cadena, string sql)
    {
        await using var cn = new NpgsqlConnection(cadena);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        return await cmd.ExecuteScalarAsync();
    }

    [Fact]
    public async Task Esquema_planilla_existe_y_la_app_puede_usarlo()
    {
        Assert.Equal(1L, await Escalar(pg.CadenaAdmin, "SELECT count(*) FROM pg_namespace WHERE nspname = 'planilla'"));
        Assert.Equal(true, await Escalar(pg.CadenaApp, "SELECT has_schema_privilege('gente360_app', 'planilla', 'USAGE')"));
        Assert.Equal(1L, await Escalar(pg.CadenaAdmin,
            "SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'planilla' AND p.proname = 'proteger_aprobado'"));
        // el historial de migraciones del segundo contexto vive en su propio esquema
        Assert.Equal(1L, await Escalar(pg.CadenaAdmin,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'planilla' AND table_name = '__ef_migrations_planillas'"));

        var ctx = new ContextoPrueba { InstitucionId = 1 };
        await using var db = pg.CrearPlanillasApp(ctx);
        Assert.True(await db.Database.CanConnectAsync());
    }

    [Fact]
    public async Task App_no_puede_crear_objetos_en_planilla()
    {
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand("CREATE TABLE planilla.intruso (id int)", cn);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Equal("42501", ex.SqlState);
    }

    [Fact]
    public async Task Migrar_dos_veces_no_falla()
    {
        var opciones = new DbContextOptionsBuilder<PlanillasDbContext>()
            .UseNpgsql(pg.CadenaAdmin, n => n.MigrationsHistoryTable(PlanillasDbContext.TablaHistorial, PlanillasDbContext.Esquema))
            .Options;
        await using var db = new PlanillasDbContext(opciones);
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }
}
