using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

public sealed class UsuarioActualPrueba : IContextoUsuario
{
    public long? UsuarioId { get; set; }
}

public class BitacoraTests(PostgresFixture bd) : IClassFixture<PostgresFixture>
{
    private async Task<long> CrearUsuario(string correo)
    {
        var ctx = new ContextoPrueba { InstitucionId = null }; // admin de plataforma
        await using var db = bd.CrearContextoApp(ctx);
        var u = new Usuario { InstitucionId = null, Correo = correo, ContrasenaHash = HashContrasena.Hash("x") };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    [Fact]
    public async Task Bitacora_solo_admite_insercion()
    {
        var usuarioId = await CrearUsuario("bitacora@gente360.test");
        var ctx = new ContextoPrueba { InstitucionId = null };
        await using var db = bd.CrearContextoApp(ctx);
        var servicio = new BitacoraServicio(new FabricaContextoPrueba(bd, ctx), ctx, new UsuarioActualPrueba { UsuarioId = usuarioId });

        await servicio.Registrar("crear", "usuario", "42", "{\"nombre\":\"antes\"}");
        await servicio.Registrar("login", "sesion", null);

        var filas = await db.Bitacora.Where(b => b.UsuarioId == usuarioId).OrderBy(b => b.Id).ToListAsync();
        Assert.Equal(2, filas.Count);
        Assert.Equal("crear", filas[0].Accion);
        Assert.Equal("{\"nombre\":\"antes\"}", filas[0].ValorAnterior);
        Assert.Null(filas[1].ValorAnterior);

        // El rol de app NO puede modificar ni borrar la bitacora (GRANT solo INSERT/SELECT).
        await using var cn = new NpgsqlConnection(bd.CadenaApp);
        await cn.OpenAsync();
        foreach (var sql in new[] { "UPDATE bitacora SET accion = 'x'", "DELETE FROM bitacora", "TRUNCATE bitacora" })
        {
            await using var cmd = new NpgsqlCommand(sql, cn);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("42501", ex.SqlState); // insufficient_privilege
        }
    }

    [Fact]
    public async Task Bitacora_respeta_aislamiento_por_institucion()
    {
        var ctxA = new ContextoPrueba { InstitucionId = 301 };
        await new BitacoraServicio(new FabricaContextoPrueba(bd, ctxA), ctxA, new UsuarioActualPrueba())
            .Registrar("accion-A", "x", "1");

        // Control positivo: en contexto A la fila se lee de vuelta, con su institucion_id.
        await using (var dbA = bd.CrearContextoApp(ctxA))
        {
            var fila = Assert.Single(await dbA.Bitacora.Where(b => b.Accion == "accion-A").ToListAsync());
            Assert.Equal(301, fila.InstitucionId);
        }

        var ctxB = new ContextoPrueba { InstitucionId = 302 };
        await using var dbB = bd.CrearContextoApp(ctxB);
        Assert.Empty(await dbB.Bitacora.Where(b => b.Accion == "accion-A").ToListAsync());

        var ctxPlataforma = new ContextoPrueba { InstitucionId = null };
        await using var dbP = bd.CrearContextoApp(ctxPlataforma);
        Assert.Empty(await dbP.Bitacora.Where(b => b.Accion == "accion-A").ToListAsync());
    }

    [Fact]
    public async Task Registrar_no_confirma_los_cambios_pendientes_del_llamador()
    {
        var ctx = new ContextoPrueba { InstitucionId = null };
        await using var dbLlamador = bd.CrearContextoApp(ctx);
        var correo = $"pendiente-{Guid.NewGuid():N}@gente360.test";
        var pendiente = new Usuario { Correo = correo, ContrasenaHash = "h" };
        dbLlamador.Usuarios.Add(pendiente);

        await new BitacoraServicio(new FabricaContextoPrueba(bd, ctx), ctx, new UsuarioActualPrueba())
            .Registrar("auditar-medio-uow", "usuario", null);

        Assert.Equal(EntityState.Added, dbLlamador.Entry(pendiente).State);
        await using var otro = bd.CrearContextoApp(ctx);
        Assert.False(await otro.Usuarios.AnyAsync(u => u.Correo == correo));
        Assert.True(await otro.Bitacora.AnyAsync(b => b.Accion == "auditar-medio-uow" && b.InstitucionId == null));
    }
}
