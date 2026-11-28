using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Seguridad;

namespace Gente360.Pruebas.Unidad;

public class AutorizacionTests
{
    private readonly IAutorizacion _auth = new AutorizacionServicio();

    private static Usuario ConRol(long? institucionId, Rol rol) => new()
    {
        Id = 1,
        InstitucionId = institucionId,
        Roles = [new UsuarioRol { Rol = rol }],
    };

    [Fact]
    public void Admin_institucion_tiene_bypass_en_su_institucion()
    {
        var admin = ConRol(10, new Rol { InstitucionId = 10, Nombre = "admin", EsAdmin = true });

        Assert.True(_auth.Puede(admin, "personas", "ver"));
        Assert.True(_auth.Puede(admin, "expediente", "editar", institucionId: 10));
        // Fuera de su institucion el bypass NO aplica.
        Assert.False(_auth.Puede(admin, "personas", "ver", institucionId: 11));
    }

    [Fact]
    public void Admin_plataforma_bypass_global()
    {
        var plataforma = new Usuario { Id = 2, InstitucionId = null };

        Assert.True(_auth.Puede(plataforma, "personas", "ver"));
        Assert.True(_auth.Puede(plataforma, "personas", "ver", institucionId: 10));
        Assert.True(_auth.Puede(plataforma, "cualquiera", "borrar", institucionId: 99));
    }

    [Fact]
    public void Usuario_sin_permiso_no_puede()
    {
        var sinRoles = new Usuario { Id = 3, InstitucionId = 10 };
        var conOtroPermiso = ConRol(10, new Rol
        {
            InstitucionId = 10,
            Nombre = "consulta",
            Permisos = [new RolPermiso { Permiso = new Permiso { Recurso = "personas", Accion = "ver" } }],
        });

        Assert.False(_auth.Puede(sinRoles, "personas", "ver"));
        Assert.True(_auth.Puede(conOtroPermiso, "personas", "ver"));
        Assert.False(_auth.Puede(conOtroPermiso, "personas", "editar"));
        Assert.False(_auth.Puede(conOtroPermiso, "expediente", "ver"));
        // Permiso valido pero en otra institucion: denegado.
        Assert.False(_auth.Puede(conOtroPermiso, "personas", "ver", institucionId: 11));
    }

    [Fact]
    public void Usuario_inactivo_no_puede_ni_siendo_admin()
    {
        var admin = ConRol(10, new Rol { InstitucionId = 10, Nombre = "admin", EsAdmin = true });
        admin.Activo = false;
        Assert.False(_auth.Puede(admin, "personas", "ver"));
    }

    [Fact]
    public void Rol_admin_de_otra_institucion_no_da_bypass()
    {
        var u = ConRol(10, new Rol { InstitucionId = 99, Nombre = "admin", EsAdmin = true });
        Assert.False(_auth.Puede(u, "personas", "ver"));
    }

    [Fact]
    public void Hash_de_contrasena_verifica()
    {
        var hash = HashContrasena.Hash("Secreta-123");
        Assert.NotEqual("Secreta-123", hash);
        Assert.True(HashContrasena.Verificar("Secreta-123", hash));
        Assert.False(HashContrasena.Verificar("otra", hash));
        Assert.False(HashContrasena.Verificar("x", null));
        Assert.False(HashContrasena.Verificar("x", ""));
        Assert.False(HashContrasena.Verificar("x", "no-es-un-hash"));
    }
}
