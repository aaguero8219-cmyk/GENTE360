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
        var servicio = new BitacoraServicio(db, ctx, new UsuarioActualPrueba { UsuarioId = usuarioId });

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
        await using (var dbA = bd.CrearContextoApp(ctxA))
            await new BitacoraServicio(dbA, ctxA, new UsuarioActualPrueba()).Registrar("accion-A", "x", "1");
        var ctxB = new ContextoPrueba { InstitucionId = 302 };
        await using var dbB = bd.CrearContextoApp(ctxB);
        Assert.DoesNotContain(await dbB.Bitacora.Select(b => b.Accion).ToListAsync(), a => a == "accion-A");
    }
}
