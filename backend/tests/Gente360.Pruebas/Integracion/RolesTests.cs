using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>API de roles: lista con permisos, catalogo, alta/edicion/desactivacion y baranda de administrador.</summary>
public class RolesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record RolDto(long Id, string Nombre, bool EsAdmin, bool Activo, string[] Permisos);
    private record PermisoDto(string Recurso, string Accion, string Clave);
    private record Crear(string Nombre, bool EsAdmin, string[] Permisos);
    private record Editar(string Nombre, bool EsAdmin, bool Activo, string[] Permisos);
    private record CreadoDto(long Id);
    private record AsignarRoles(long[] RolIds);

    private static async Task<long> RolDe(DatosTenant d, long usuarioId)
    {
        await using var db = d.Admin();
        return await db.UsuarioRoles.Where(x => x.UsuarioId == usuarioId).Select(x => x.RolId).SingleAsync();
    }

    private static async Task<long> CrearRolApi(HttpClient c, string nombre, bool esAdmin, params string[] permisos)
    {
        var r = await c.PostAsJsonAsync("/roles", new Crear(nombre, esAdmin, permisos));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<CreadoDto>())!.Id;
    }

    [Fact]
    public async Task Lista_roles_de_la_institucion_con_sus_permisos()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-lista-a");
        var b = await d.Institucion("rol-lista-b");
        var lector = await d.Usuario(a, "lec@rol-lista-a.test", false, ("roles", "ver"), ("personas", "ver"));
        await d.Usuario(b, "x@rol-lista-b.test", false, ("personas", "ver"));
        var c = d.Cliente(lector, a);

        var lista = (await c.GetFromJsonAsync<List<RolDto>>("/roles"))!;

        var rolLector = Assert.Single(lista);
        Assert.Equal(await RolDe(d, lector), rolLector.Id);
        Assert.True(rolLector.Activo);
        Assert.Equal(new[] { "personas.ver", "personas.ver.todas", "roles.ver" }, rolLector.Permisos);
    }

    [Fact]
    public async Task Catalogo_de_permisos_devuelve_el_catalogo_global()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-cat");
        var lector = await d.Usuario(a, "lec@rol-cat.test", false, ("roles", "ver"));
        var c = d.Cliente(lector, a);

        var cat = (await c.GetFromJsonAsync<List<PermisoDto>>("/permisos"))!;

        Assert.Contains(cat, p => p.Clave == "roles.editar" && p.Recurso == "roles" && p.Accion == "editar");
        Assert.Contains(cat, p => p.Clave == "personas.ver");
    }

    [Fact]
    public async Task Crear_rol_con_permisos_y_asignarlo_da_exactamente_esos_permisos()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-crear");
        var admin = await d.Usuario(a, "adm@rol-crear.test", admin: true);
        var otro = await d.Usuario(a, "otro@rol-crear.test", false, ("roles", "ver"));
        var c = d.Cliente(admin, a);

        var rolId = await CrearRolApi(c, "Analista", false, "personas.ver", "expediente.ver");
        var asignar = await c.PutAsJsonAsync($"/usuarios/{otro}/roles", new AsignarRoles([rolId]));
        Assert.Equal(HttpStatusCode.NoContent, asignar.StatusCode);

        var permisos = (await d.Cliente(otro, a).GetFromJsonAsync<string[]>("/me/permisos"))!;
        Assert.Equal(new[] { "expediente.ver", "personas.ver" }, permisos.Order().ToArray());

        var lista = (await c.GetFromJsonAsync<List<RolDto>>("/roles"))!;
        var creado = Assert.Single(lista, r => r.Id == rolId);
        Assert.Equal(new[] { "expediente.ver", "personas.ver" }, creado.Permisos);

        await using var db = d.Admin();
        Assert.True(await db.Bitacora.AnyAsync(x => x.InstitucionId == a && x.Accion == "rol_creado"));
    }

    [Fact]
    public async Task Nombre_duplicado_da_409()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-dup");
        var admin = await d.Usuario(a, "adm@rol-dup.test", admin: true);
        var c = d.Cliente(admin, a);
        await CrearRolApi(c, "Unico", false);

        var r = await c.PostAsJsonAsync("/roles", new Crear("Unico", false, []));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Permiso_inexistente_da_400()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-perm400");
        var admin = await d.Usuario(a, "adm@rol-perm400.test", admin: true);
        var c = d.Cliente(admin, a);

        var r = await c.PostAsJsonAsync("/roles", new Crear("X", false, ["personas.ver", "no.existe"]));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Editar_reemplaza_permisos_y_registra_bitacora()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-editar");
        var admin = await d.Usuario(a, "adm@rol-editar.test", admin: true);
        var c = d.Cliente(admin, a);
        var rolId = await CrearRolApi(c, "Editable", false, "personas.ver");

        var r = await c.PutAsJsonAsync($"/roles/{rolId}", new Editar("Renombrado", false, true, ["bitacora.ver"]));

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        var rol = (await c.GetFromJsonAsync<List<RolDto>>("/roles"))!.Single(x => x.Id == rolId);
        Assert.Equal("Renombrado", rol.Nombre);
        Assert.Equal(new[] { "bitacora.ver" }, rol.Permisos);
        await using var db = d.Admin();
        Assert.True(await db.Bitacora.AnyAsync(x => x.InstitucionId == a && x.Accion == "rol_editado"));
    }

    [Fact]
    public async Task Desmarcar_admin_o_desactivar_el_ultimo_rol_admin_con_usuarios_da_409()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-ultimo");
        var admin = await d.Usuario(a, "adm@rol-ultimo.test", admin: true);
        await d.Usuario(a, "otro@rol-ultimo.test");
        var rolAdmin = await RolDe(d, admin);
        var c = d.Cliente(admin, a);

        var demote = await c.PutAsJsonAsync($"/roles/{rolAdmin}", new Editar("r", false, true, []));
        var desact = await c.PutAsJsonAsync($"/roles/{rolAdmin}", new Editar("r", true, false, []));
        var del = await c.DeleteAsync($"/roles/{rolAdmin}");

        Assert.Equal(HttpStatusCode.Conflict, demote.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, desact.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, del.StatusCode);
        await using var db = d.Admin();
        var rol = await db.Roles.AsNoTracking().SingleAsync(x => x.Id == rolAdmin);
        Assert.True(rol.EsAdmin);
        Assert.True(rol.Activo);
    }

    [Fact]
    public async Task Desactivar_rol_admin_es_posible_si_otro_admin_activo_queda()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-otroadm");
        var admin1 = await d.Usuario(a, "a1@rol-otroadm.test", admin: true);
        var admin2 = await d.Usuario(a, "a2@rol-otroadm.test", admin: true);
        var rol1 = await RolDe(d, admin1);
        var c = d.Cliente(admin2, a);

        var r = await c.DeleteAsync($"/roles/{rol1}");

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        await using var db = d.Admin();
        Assert.False((await db.Roles.AsNoTracking().SingleAsync(x => x.Id == rol1)).Activo);
        Assert.True(await db.Bitacora.AnyAsync(x => x.InstitucionId == a && x.Accion == "rol_desactivado"));
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-aisl-a");
        var b = await d.Institucion("rol-aisl-b");
        var adminA = await d.Usuario(a, "adm@rol-aisl-a.test", admin: true);
        var adminB = await d.Usuario(b, "adm@rol-aisl-b.test", admin: true);
        var rolB = await RolDe(d, adminB);
        var c = d.Cliente(adminA, a);

        var lista = (await c.GetFromJsonAsync<List<RolDto>>("/roles"))!;
        var put = await c.PutAsJsonAsync($"/roles/{rolB}", new Editar("hack", false, false, []));
        var del = await c.DeleteAsync($"/roles/{rolB}");

        Assert.DoesNotContain(lista, r => r.Id == rolB);
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, del.StatusCode);
    }

    [Fact]
    public async Task Sin_permiso_da_403()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-403");
        var lector = await d.Usuario(a, "lec@rol-403.test", false, ("roles", "ver"));
        var sin = await d.Usuario(a, "sin@rol-403.test");
        var rolLector = await RolDe(d, lector);

        Assert.Equal(HttpStatusCode.Forbidden, (await d.Cliente(sin, a).GetAsync("/roles")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await d.Cliente(lector, a).PostAsJsonAsync("/roles", new Crear("n", false, []))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await d.Cliente(lector, a).DeleteAsync($"/roles/{rolLector}")).StatusCode);
    }

    [Fact]
    public async Task Desactivar_rol_retira_sus_permisos_a_quienes_lo_tienen()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-desact-authz");
        var admin = await d.Usuario(a, "adm@rol-desact-authz.test", admin: true);
        var otro = await d.Usuario(a, "otro@rol-desact-authz.test");
        var c = d.Cliente(admin, a);
        var rolId = await CrearRolApi(c, "Temporal", false, "personas.ver");
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{otro}/roles", new AsignarRoles([rolId]))).StatusCode);
        Assert.Contains("personas.ver", (await d.Cliente(otro, a).GetFromJsonAsync<string[]>("/me/permisos"))!);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/roles/{rolId}")).StatusCode);

        Assert.DoesNotContain("personas.ver", (await d.Cliente(otro, a).GetFromJsonAsync<string[]>("/me/permisos"))!);
    }

    [Fact]
    public async Task Editar_conservando_un_permiso_y_agregando_otro_da_exactamente_ambos()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rol-solapa");
        var admin = await d.Usuario(a, "adm@rol-solapa.test", admin: true);
        var c = d.Cliente(admin, a);
        var rolId = await CrearRolApi(c, "Solapado", false, "personas.ver");

        var r = await c.PutAsJsonAsync($"/roles/{rolId}", new Editar("Solapado", false, true, ["personas.ver", "bitacora.ver"]));

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        var rol = (await c.GetFromJsonAsync<List<RolDto>>("/roles"))!.Single(x => x.Id == rolId);
        Assert.Equal(new[] { "bitacora.ver", "personas.ver" }, rol.Permisos);
    }
}
