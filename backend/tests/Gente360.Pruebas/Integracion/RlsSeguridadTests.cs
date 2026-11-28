using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

/// <summary>RLS e integridad entre tenants de usuario, rol, usuario_rol y rol_permiso.</summary>
public class RlsSeguridadTests(PostgresFixture bd) : IClassFixture<PostgresFixture>
{
    private static string U() => Guid.NewGuid().ToString("N");

    private Gente360DbContext Ctx(long? inst) => bd.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });

    private async Task<long> NuevaInstitucion()
    {
        await using var db = Ctx(null);
        var i = new Institucion { Nombre = "Inst-" + U(), Tipo = TipoInstitucion.Publico, PaqueteNormativo = "x" };
        db.Instituciones.Add(i);
        await db.SaveChangesAsync();
        return i.Id;
    }

    private async Task<(long UsuarioId, long RolId)> Sembrar(long? inst)
    {
        await using var db = Ctx(inst);
        var rol = new Rol { InstitucionId = inst, Nombre = "rol-" + U() };
        var usuario = new Usuario { InstitucionId = inst, Correo = U() + "@t.test", ContrasenaHash = "h" };
        db.AddRange(rol, usuario);
        await db.SaveChangesAsync();
        var permiso = await db.Permisos.FirstAsync();
        db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = usuario.Id, RolId = rol.Id, InstitucionId = inst });
        db.RolPermisos.Add(new RolPermiso { RolId = rol.Id, PermisoId = permiso.Id, InstitucionId = inst });
        await db.SaveChangesAsync();
        return (usuario.Id, rol.Id);
    }

    private async Task Verificar<T>(Func<Gente360DbContext, IQueryable<T>> consulta,
        long a, long b, Func<T, long?> inst, Func<T, long> id, long idA)
    {
        await using (var dbA = Ctx(a)) // control positivo: A lee de vuelta lo suyo
        {
            var filas = await consulta(dbA).ToListAsync();
            Assert.Contains(filas, f => id(f) == idA);
            Assert.All(filas, f => Assert.Equal(a, inst(f)));
        }
        await using (var dbB = Ctx(b))
            Assert.DoesNotContain(await consulta(dbB).ToListAsync(), f => id(f) == idA);
        await using (var dbP = Ctx(null)) // plataforma: solo filas con institucion_id NULL
            Assert.All(await consulta(dbP).ToListAsync(), f => Assert.Null(inst(f)));
    }

    [Fact]
    public async Task Usuario_aislado_por_institucion()
    {
        long a = await NuevaInstitucion(), b = await NuevaInstitucion();
        var (uA, _) = await Sembrar(a);
        await Sembrar(null);
        await Verificar(db => db.Usuarios, a, b, x => x.InstitucionId, x => x.Id, uA);
    }

    [Fact]
    public async Task Rol_aislado_por_institucion()
    {
        long a = await NuevaInstitucion(), b = await NuevaInstitucion();
        var (_, rA) = await Sembrar(a);
        await Sembrar(null);
        await Verificar(db => db.Roles, a, b, x => x.InstitucionId, x => x.Id, rA);
    }

    [Fact]
    public async Task UsuarioRol_aislado_por_institucion()
    {
        long a = await NuevaInstitucion(), b = await NuevaInstitucion();
        var (uA, _) = await Sembrar(a);
        await Sembrar(null);
        await Verificar(db => db.UsuarioRoles, a, b, x => x.InstitucionId, x => x.UsuarioId, uA);
    }

    [Fact]
    public async Task RolPermiso_aislado_por_institucion()
    {
        long a = await NuevaInstitucion(), b = await NuevaInstitucion();
        var (_, rA) = await Sembrar(a);
        await Sembrar(null);
        await Verificar(db => db.RolPermisos, a, b, x => x.InstitucionId, x => x.RolId, rA);
    }

    [Fact]
    public async Task Enlazar_rol_de_otra_institucion_falla()
    {
        long a = await NuevaInstitucion(), b = await NuevaInstitucion();
        var (uA, _) = await Sembrar(a);
        var (_, rB) = await Sembrar(b);

        await using (var db = Ctx(a))
        {
            db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = uA, RolId = rB, InstitucionId = a });
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal("23503", ((PostgresException)ex.InnerException!).SqlState);
        }
        await using (var db = Ctx(a))
        {
            var permisoId = (await db.Permisos.OrderBy(p => p.Id).Skip(1).FirstAsync()).Id; // distinto al ya enlazado (evita 23505)
            db.RolPermisos.Add(new RolPermiso { RolId = rB, PermisoId = permisoId, InstitucionId = a });
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal("23503", ((PostgresException)ex.InnerException!).SqlState);
        }
    }

    [Fact]
    public async Task Permiso_es_catalogo_sembrado_y_la_app_no_puede_insertar()
    {
        await using var db = Ctx(null);
        Assert.True(await db.Permisos.AnyAsync(p => p.Recurso == "personas" && p.Accion == "ver"));
        db.Permisos.Add(new Permiso { Recurso = "x-" + U(), Accion = "ver" });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal("42501", ((PostgresException)ex.InnerException!).SqlState);
    }
}
