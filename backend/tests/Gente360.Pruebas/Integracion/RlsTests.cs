using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

public class RlsTests(PostgresFixture bd) : IClassFixture<PostgresFixture>
{
    private async Task Insertar(ContextoPrueba ctx, long inst, string nombre)
    {
        ctx.InstitucionId = inst;
        await using var db = bd.CrearContextoApp(ctx);
        db.InstitucionDemoRls.Add(new InstitucionDemoRls { InstitucionId = inst, Nombre = nombre });
        await db.SaveChangesAsync();
    }

    private async Task<List<string>> Leer(ContextoPrueba ctx, long? inst)
    {
        ctx.InstitucionId = inst;
        await using var db = bd.CrearContextoApp(ctx);
        return await db.InstitucionDemoRls.Select(x => x.Nombre).OrderBy(x => x).ToListAsync();
    }

    [Fact]
    public async Task Rls_oculta_filas_de_otra_institucion()
    {
        var ctx = new ContextoPrueba();
        await Insertar(ctx, 101, "fila-A-1");
        await Insertar(ctx, 102, "fila-B-1");

        Assert.Equal(["fila-A-1"], await Leer(ctx, 101));
        Assert.Equal(["fila-B-1"], await Leer(ctx, 102));
        Assert.Empty(await Leer(ctx, null)); // sin institucion no se ve nada
    }

    [Fact]
    public async Task Rls_resetea_variable_entre_conexiones_del_pool()
    {
        var ctx = new ContextoPrueba();
        await Insertar(ctx, 201, "pool-A");
        await Insertar(ctx, 202, "pool-B");

        // MaxPoolSize=1: las lecturas reutilizan la misma conexion fisica.
        Assert.Contains("pool-A", await Leer(ctx, 201));
        var comoB = await Leer(ctx, 202);
        Assert.DoesNotContain("pool-A", comoB);
        Assert.Contains("pool-B", comoB);
        Assert.Empty(await Leer(ctx, null));
    }

    [Fact]
    public async Task Rol_de_app_no_es_superusuario_ni_bypassrls()
    {
        await using var cn = new NpgsqlConnection(bd.CadenaApp);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT rolsuper OR rolbypassrls FROM pg_roles WHERE rolname = current_user", cn);
        Assert.False((bool)(await cmd.ExecuteScalarAsync())!);
    }
}
