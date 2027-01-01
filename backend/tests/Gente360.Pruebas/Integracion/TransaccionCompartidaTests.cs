using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Inc 38 Task 1: el contexto de planillas se monta sobre la MISMA conexion y transaccion abiertas de
/// <see cref="Gente360DbContext"/>. Alcance como el del callback de RUBRICA: institucion fijada con
/// <see cref="ContextoInstitucionPeticion.Establecer"/> y sin HttpContext ni usuario.
/// </summary>
public class TransaccionCompartidaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Codigo(string prefijo) => (prefijo + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private async Task ConAlcance(long inst, Func<Gente360DbContext, Task> uso)
    {
        await using var fabrica = new FabricaApi(pg.CadenaApp);
        using var scope = fabrica.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
        await uso(scope.ServiceProvider.GetRequiredService<Gente360DbContext>());
    }

    private static PlusSalarial Plus(long inst, string codigo) => new()
    {
        InstitucionId = inst, Codigo = codigo, Descripcion = "Plus de prueba", Tipo = TipoPlus.Anios, Activo = true,
        CreadoPor = 1, CreadoEn = DateTimeOffset.UtcNow,
    };

    private static Bitacora Fila(long inst, string marca) => new()
    {
        InstitucionId = inst, Accion = "prueba.transaccion_compartida", Entidad = "TransaccionCompartida", EntidadId = marca,
        Fecha = DateTimeOffset.UtcNow,
    };

    private async Task<long> Contar(long inst, string sql, string valor)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn))
        {
            set.Parameters.AddWithValue("v", inst.ToString());
            await set.ExecuteNonQueryAsync();
        }
        await using var cmd = new NpgsqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("v", valor);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private Task<long> Pluses(long inst, string codigo) =>
        Contar(inst, "SELECT count(*) FROM planilla.plus_salarial WHERE codigo = @v", codigo);

    private Task<long> Bitacoras(long inst, string marca) =>
        Contar(inst, "SELECT count(*) FROM bitacora WHERE entidad = 'TransaccionCompartida' AND entidad_id = @v", marca);

    private async Task EscribirEnAmbos(long inst, string marca, string codigo, bool confirmar)
    {
        await ConAlcance(inst, async general =>
        {
            await using var tx = await general.Database.BeginTransactionAsync();
            general.Bitacora.Add(Fila(inst, marca));
            await general.SaveChangesAsync();
            await using (var planillas = await TransaccionCompartida.PlanillasAsync(general, default))
            {
                planillas.Pluses.Add(Plus(inst, codigo));
                await planillas.SaveChangesAsync();
            }
            if (confirmar) await tx.CommitAsync();
            else await tx.RollbackAsync();
        });
    }

    [Fact]
    public async Task commit_escribe_en_los_dos_esquemas()
    {
        var inst = await new DatosTenant(pg).Institucion("tx-comp-commit");
        var marca = Guid.NewGuid().ToString("N");
        var codigo = Codigo("TXC");

        await EscribirEnAmbos(inst, marca, codigo, confirmar: true);

        Assert.Equal(1L, await Bitacoras(inst, marca));
        Assert.Equal(1L, await Pluses(inst, codigo));
    }

    [Fact]
    public async Task rollback_no_deja_nada_en_ninguno()
    {
        var inst = await new DatosTenant(pg).Institucion("tx-comp-rollback");
        var marca = Guid.NewGuid().ToString("N");
        var codigo = Codigo("TXR");

        await EscribirEnAmbos(inst, marca, codigo, confirmar: false);

        Assert.Equal(0L, await Bitacoras(inst, marca));
        Assert.Equal(0L, await Pluses(inst, codigo));
    }

    [Fact]
    public async Task la_institucion_de_la_conexion_rige_en_planillas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("tx-comp-rls-a");
        var otra = await d.Institucion("tx-comp-rls-b");

        await ConAlcance(inst, async general =>
        {
            await using var tx = await general.Database.BeginTransactionAsync();
            await using var planillas = await TransaccionCompartida.PlanillasAsync(general, default);

            var valor = await planillas.Database.SqlQueryRaw<string>(
                "SELECT current_setting('app.institucion_id', true) AS \"Value\"").SingleAsync();
            Assert.Equal(inst.ToString(), valor);

            var ex = await Assert.ThrowsAsync<PostgresException>(() => planillas.Database.ExecuteSqlRawAsync(
                "INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, creado_por, creado_en) " +
                "VALUES ({0}, {1}, 'Plus ajeno', 'Anios', true, 1, now())", otra, Codigo("TXO")));
            Assert.Equal("42501", ex.SqlState);
        });
    }

    [Fact]
    public async Task sin_transaccion_abierta_lanza()
    {
        var inst = await new DatosTenant(pg).Institucion("tx-comp-sin-tx");

        await ConAlcance(inst, async general =>
            await Assert.ThrowsAsync<InvalidOperationException>(() => TransaccionCompartida.PlanillasAsync(general, default)));
    }
}
