using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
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

    [Fact]
    public async Task Sin_permiso_usuarios_ver_la_lista_da_403()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("usr-403ver");
        var u = await d.Usuario(a, "x@usr-403ver.test");

        Assert.Equal(HttpStatusCode.Forbidden, (await d.Cliente(u, a).GetAsync("/usuarios")).StatusCode);
    }
}
