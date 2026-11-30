using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>API de usuarios: lista de la institucion y enlace usuario-persona.</summary>
public class UsuariosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record UsuarioDto(long Id, string Correo, string Nombre, bool Activo, bool MfaHabilitado,
        long? PersonaId, string? PersonaNombre, string[] Roles);
    private record Asignar(long? PersonaId);

    private static async Task<long> NuevaPersona(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = numero,
            Nombre = "Ana" + numero, PrimerApellido = "Mora", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    [Fact]
    public async Task Lista_solo_devuelve_usuarios_de_la_institucion_del_actor()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-lista-a");
        var b = await d.Institucion("usr-lista-b");
        var admin = await d.Usuario(a, "adm@usr-lista-a.test", admin: true);
        var otroA = await d.Usuario(a, "otro@usr-lista-a.test");
        var ajeno = await d.Usuario(b, "x@usr-lista-b.test");
        var c = d.Cliente(admin, a);

        var lista = (await c.GetFromJsonAsync<List<UsuarioDto>>("/usuarios"))!;

        Assert.Contains(lista, u => u.Id == admin);
        Assert.Contains(lista, u => u.Id == otroA);
        Assert.DoesNotContain(lista, u => u.Id == ajeno);
    }

    [Fact]
    public async Task Asignar_persona_de_otra_institucion_da_404()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-ajena-a");
        var b = await d.Institucion("usr-ajena-b");
        var admin = await d.Usuario(a, "adm@usr-ajena-a.test", admin: true);
        var pAjena = await NuevaPersona(d, b, "9001");
        var c = d.Cliente(admin, a);

        var r = await c.PutAsJsonAsync($"/usuarios/{admin}/persona", new Asignar(pAjena));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Asignar_a_usuario_de_otra_institucion_da_404()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-uajeno-a");
        var b = await d.Institucion("usr-uajeno-b");
        var admin = await d.Usuario(a, "adm@usr-uajeno-a.test", admin: true);
        var ajeno = await d.Usuario(b, "x@usr-uajeno-b.test");
        var p = await NuevaPersona(d, a, "9002");
        var c = d.Cliente(admin, a);

        var r = await c.PutAsJsonAsync($"/usuarios/{ajeno}/persona", new Asignar(p));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Asignar_persona_ya_ligada_a_otro_usuario_da_409()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-dup");
        var admin = await d.Usuario(a, "adm@usr-dup.test", admin: true);
        var otro = await d.Usuario(a, "otro@usr-dup.test");
        var p = await NuevaPersona(d, a, "9003");
        var c = d.Cliente(admin, a);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{otro}/persona", new Asignar(p))).StatusCode);

        var r = await c.PutAsJsonAsync($"/usuarios/{admin}/persona", new Asignar(p));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Asignar_y_desligar_persona_ok_204()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-ok");
        var admin = await d.Usuario(a, "adm@usr-ok.test", admin: true);
        var p = await NuevaPersona(d, a, "9004");
        var c = d.Cliente(admin, a);

        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{admin}/persona", new Asignar(p))).StatusCode);
        var ligado = (await c.GetFromJsonAsync<List<UsuarioDto>>("/usuarios"))!.Single(u => u.Id == admin);
        Assert.Equal(p, ligado.PersonaId);
        Assert.Equal("Ana9004 Mora", ligado.PersonaNombre);

        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{admin}/persona", new Asignar(null))).StatusCode);
        var libre = (await c.GetFromJsonAsync<List<UsuarioDto>>("/usuarios"))!.Single(u => u.Id == admin);
        Assert.Null(libre.PersonaId);
        Assert.Null(libre.PersonaNombre);

        await using var db = d.Admin();
        var acciones = await db.Bitacora.Where(x => x.InstitucionId == a && x.Entidad == "usuario")
            .Select(x => x.Accion).ToListAsync();
        Assert.Contains("usuario_persona_asignada", acciones);
        Assert.Contains("usuario_persona_desligada", acciones);
        // El campo de bitacora es ValorAnterior: al desligar guarda la persona que estaba ligada.
        var desligada = await db.Bitacora.SingleAsync(x => x.InstitucionId == a && x.Accion == "usuario_persona_desligada");
        Assert.Equal($"{{\"personaId\":{p}}}", desligada.ValorAnterior);
    }

    [Fact]
    public async Task Sin_permiso_usuarios_editar_da_403()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-403");
        var lector = await d.Usuario(a, "lec@usr-403.test", permisos: ("usuarios", "ver"));
        var p = await NuevaPersona(d, a, "9005");
        var c = d.Cliente(lector, a);

        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/usuarios")).StatusCode);
        var r = await c.PutAsJsonAsync($"/usuarios/{lector}/persona", new Asignar(p));

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    private record Crear(string Correo, string Nombre, long[] RolIds);
    private record Editar(string Nombre, bool Activo);
    private record Roles(long[] RolIds);
    private record CreadoDto(long Id, string ClaveTemporal);
    private record ClaveDto(string ClaveTemporal);

    private static async Task<long> NuevoRol(DatosTenant d, long inst, bool admin = false, bool activo = true)
    {
        await using var db = d.Admin();
        var r = new Rol { InstitucionId = inst, Nombre = "rol-" + Guid.NewGuid().ToString("N"), EsAdmin = admin, Activo = activo };
        db.Roles.Add(r);
        await db.SaveChangesAsync();
        return r.Id;
    }

    [Fact]
    public async Task Crear_usuario_ok_201_con_clave_temporal_y_debe_cambiar()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-crear");
        var admin = await d.Usuario(a, "adm@usr-crear.test", admin: true);
        var rol = await NuevoRol(d, a);
        var c = d.Cliente(admin, a);

        var r = await c.PostAsJsonAsync("/usuarios", new Crear("Nuevo@Usr-Crear.test", "Nuevo", [rol]));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<CreadoDto>())!;
        Assert.False(string.IsNullOrWhiteSpace(dto.ClaveTemporal));
        await using var db = d.Admin();
        var u = await db.Usuarios.Include(x => x.Roles).SingleAsync(x => x.Id == dto.Id);
        Assert.True(u.DebeCambiarClave);
        Assert.True(u.Activo);
        Assert.Equal("nuevo@usr-crear.test", u.Correo);
        Assert.Equal(a, u.InstitucionId);
        Assert.Equal(rol, Assert.Single(u.Roles).RolId);
        Assert.NotEqual(dto.ClaveTemporal, u.ContrasenaHash);
        Assert.True(await db.Bitacora.AnyAsync(x => x.InstitucionId == a && x.Accion == "usuario_creado"));
    }

    [Fact]
    public async Task Crear_usuario_con_correo_duplicado_da_409()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-crear-dup");
        var admin = await d.Usuario(a, "adm@usr-crear-dup.test", admin: true);
        var c = d.Cliente(admin, a);

        var r = await c.PostAsJsonAsync("/usuarios", new Crear("ADM@usr-crear-dup.test", "Otro", []));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Crear_usuario_con_correo_invalido_da_400()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-crear-inv");
        var admin = await d.Usuario(a, "adm@usr-crear-inv.test", admin: true);

        var r = await d.Cliente(admin, a).PostAsJsonAsync("/usuarios", new Crear("no-es-correo", "X", []));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Crear_usuario_con_rol_de_otra_institucion_da_400()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-rolaj-a");
        var b = await d.Institucion("usr-rolaj-b");
        var admin = await d.Usuario(a, "adm@usr-rolaj-a.test", admin: true);
        var rolAjeno = await NuevoRol(d, b);

        var r = await d.Cliente(admin, a).PostAsJsonAsync("/usuarios", new Crear("n@usr-rolaj-a.test", "N", [rolAjeno]));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Crear_usuario_con_rol_inactivo_da_400()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-rolinact");
        var admin = await d.Usuario(a, "adm@usr-rolinact.test", admin: true);
        var rol = await NuevoRol(d, a, activo: false);

        var r = await d.Cliente(admin, a).PostAsJsonAsync("/usuarios", new Crear("n@usr-rolinact.test", "N", [rol]));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Actor_de_una_institucion_no_crea_ni_edita_en_otra()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-xt-a");
        var b = await d.Institucion("usr-xt-b");
        var adminA = await d.Usuario(a, "adm@usr-xt-a.test", admin: true);
        var enB = await d.Usuario(b, "x@usr-xt-b.test");
        var c = d.Cliente(adminA, a);

        var crea = await c.PostAsJsonAsync("/usuarios", new Crear("nuevo@usr-xt-a.test", "N", []));
        var dto = (await crea.Content.ReadFromJsonAsync<CreadoDto>())!;
        await using var db = d.Admin();
        Assert.Equal(a, (await db.Usuarios.SingleAsync(u => u.Id == dto.Id)).InstitucionId);

        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync($"/usuarios/{enB}", new Editar("Hack", false))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync($"/usuarios/{enB}/roles", new Roles([]))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/usuarios/{enB}/reset-clave", null)).StatusCode);
        Assert.True((await db.Usuarios.SingleAsync(u => u.Id == enB)).Activo);
    }

    [Fact]
    public async Task Editar_usuario_ok_204_y_desactivar_no_admin()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-edit");
        var admin = await d.Usuario(a, "adm@usr-edit.test", admin: true);
        var otro = await d.Usuario(a, "otro@usr-edit.test");

        var r = await d.Cliente(admin, a).PutAsJsonAsync($"/usuarios/{otro}", new Editar("Nombre Nuevo", false));

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        await using var db = d.Admin();
        var u = await db.Usuarios.SingleAsync(x => x.Id == otro);
        Assert.Equal("Nombre Nuevo", u.Nombre);
        Assert.False(u.Activo);
        Assert.True(await db.Bitacora.AnyAsync(x => x.InstitucionId == a && x.Accion == "usuario_editado"));
    }

    [Fact]
    public async Task Desactivar_al_ultimo_admin_da_409()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-ultadm");
        var admin = await d.Usuario(a, "adm@usr-ultadm.test", admin: true);
        var gestor = await d.Usuario(a, "gestor@usr-ultadm.test", permisos: ("usuarios", "editar"));

        var r = await d.Cliente(gestor, a).PutAsJsonAsync($"/usuarios/{admin}", new Editar("Admin", false));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        await using var db = d.Admin();
        Assert.True((await db.Usuarios.SingleAsync(u => u.Id == admin)).Activo);
    }

    [Fact]
    public async Task Un_admin_inactivo_no_cuenta_como_otro_admin()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-adminact");
        var activo = await d.Usuario(a, "act@usr-adminact.test", admin: true);
        var inactivo = await d.Usuario(a, "ina@usr-adminact.test", admin: true);
        await using (var db0 = d.Admin())
        {
            (await db0.Usuarios.SingleAsync(u => u.Id == inactivo)).Activo = false;
            await db0.SaveChangesAsync();
        }

        var r = await d.Cliente(activo, a).PutAsJsonAsync($"/usuarios/{activo}", new Editar("Act", false));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Desactivar_a_un_admin_si_hay_otro_admin_activo_ok()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-dosadm");
        var admin1 = await d.Usuario(a, "a1@usr-dosadm.test", admin: true);
        var admin2 = await d.Usuario(a, "a2@usr-dosadm.test", admin: true);

        var r = await d.Cliente(admin1, a).PutAsJsonAsync($"/usuarios/{admin2}", new Editar("A2", false));

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
    }

    [Fact]
    public async Task Quitar_el_rol_admin_al_ultimo_admin_da_409()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-quitadm");
        var admin = await d.Usuario(a, "adm@usr-quitadm.test", admin: true);
        var gestor = await d.Usuario(a, "gestor@usr-quitadm.test", permisos: ("usuarios", "editar"));
        var rolComun = await NuevoRol(d, a);
        var c = d.Cliente(gestor, a);

        var r = await c.PutAsJsonAsync($"/usuarios/{admin}/roles", new Roles([rolComun]));
        var vacio = await c.PutAsJsonAsync($"/usuarios/{admin}/roles", new Roles([]));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, vacio.StatusCode);
        await using var db = d.Admin();
        Assert.Equal(1, await db.UsuarioRoles.CountAsync(x => x.UsuarioId == admin));
    }

    [Fact]
    public async Task Reemplazar_roles_ok_204_y_conserva_admin_si_se_reasigna_rol_admin()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-roles");
        var admin = await d.Usuario(a, "adm@usr-roles.test", admin: true);
        var otro = await d.Usuario(a, "otro@usr-roles.test");
        var rolAdmin = await NuevoRol(d, a, admin: true);
        var rolComun = await NuevoRol(d, a);
        var c = d.Cliente(admin, a);

        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{otro}/roles", new Roles([rolComun]))).StatusCode);
        // El unico admin cambia a otro rol admin: la invariante se conserva.
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{admin}/roles", new Roles([rolAdmin]))).StatusCode);

        await using var db = d.Admin();
        Assert.Equal([rolComun], await db.UsuarioRoles.Where(x => x.UsuarioId == otro).Select(x => x.RolId).ToArrayAsync());
        Assert.Equal([rolAdmin], await db.UsuarioRoles.Where(x => x.UsuarioId == admin).Select(x => x.RolId).ToArrayAsync());
        Assert.True(await db.Bitacora.AnyAsync(x => x.InstitucionId == a && x.Accion == "usuario_roles"));
    }

    [Fact]
    public async Task Asignar_rol_de_otra_institucion_da_400()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-rolesaj-a");
        var b = await d.Institucion("usr-rolesaj-b");
        var admin = await d.Usuario(a, "adm@usr-rolesaj-a.test", admin: true);
        var rolAjeno = await NuevoRol(d, b);

        var r = await d.Cliente(admin, a).PutAsJsonAsync($"/usuarios/{admin}/roles", new Roles([rolAjeno]));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Reset_clave_devuelve_temporal_y_exige_cambio()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-reset");
        var admin = await d.Usuario(a, "adm@usr-reset.test", admin: true);
        var otro = await d.Usuario(a, "otro@usr-reset.test");
        string hashAntes;
        await using (var db0 = d.Admin()) hashAntes = (await db0.Usuarios.SingleAsync(u => u.Id == otro)).ContrasenaHash;

        var r = await d.Cliente(admin, a).PostAsync($"/usuarios/{otro}/reset-clave", null);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<ClaveDto>())!;
        Assert.False(string.IsNullOrWhiteSpace(dto.ClaveTemporal));
        await using var db = d.Admin();
        var u = await db.Usuarios.SingleAsync(x => x.Id == otro);
        Assert.True(u.DebeCambiarClave);
        Assert.NotEqual(hashAntes, u.ContrasenaHash);
        Assert.True(Gente360.Infraestructura.Seguridad.HashContrasena.Verificar(dto.ClaveTemporal, u.ContrasenaHash));
        Assert.True(await db.Bitacora.AnyAsync(x => x.InstitucionId == a && x.Accion == "usuario_clave_reseteada"));
    }

    [Fact]
    public async Task Escrituras_sin_permiso_editar_dan_403()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-403crud");
        var lector = await d.Usuario(a, "lec@usr-403crud.test", permisos: ("usuarios", "ver"));
        var c = d.Cliente(lector, a);

        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/usuarios", new Crear("n@usr-403crud.test", "N", []))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync($"/usuarios/{lector}", new Editar("N", true))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync($"/usuarios/{lector}/roles", new Roles([]))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/usuarios/{lector}/reset-clave", null)).StatusCode);
    }

    [Fact]
    public async Task Sin_permiso_usuarios_ver_la_lista_da_403()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-403ver");
        var u = await d.Usuario(a, "x@usr-403ver.test");

        Assert.Equal(HttpStatusCode.Forbidden, (await d.Cliente(u, a).GetAsync("/usuarios")).StatusCode);
    }
}
