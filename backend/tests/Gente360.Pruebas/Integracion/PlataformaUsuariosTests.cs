using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Semilla;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Inc 28: alta de cuentas de PLATAFORMA (usuario con institucion_id null y rol admin_plataforma). Existen para la doble
/// aprobacion de los parametros nacionales (quien propone no aprueba), asi que hacen falta al menos DOS. Solo la
/// plataforma las crea; la clave temporal se devuelve una sola vez y obliga a cambiarla. La BD es compartida: cada
/// prueba usa correos propios.
/// </summary>
public class PlataformaUsuariosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const long ActorPlataforma = 920001;

    private sealed record Crear(string Correo, string Nombre);
    private sealed record Creada(long Id, string ClaveTemporal);

    private HttpClient Plataforma(long actor = ActorPlataforma)
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", actor.ToString());
        c.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        return c;
    }

    private static string Correo(string prefijo) => prefijo + "-" + Guid.NewGuid().ToString("N")[..12] + "@plataforma.test";

    /// <summary>El rol admin_plataforma global lo siembra el Sembrador en todo ambiente real; aqui se asegura su fila.</summary>
    private async Task<long> AsegurarRolPlataforma()
    {
        await using var db = new DatosTenant(pg).Admin();
        var rol = await db.Roles.FirstOrDefaultAsync(r => r.InstitucionId == null && r.Nombre == Sembrador.RolAdminPlataforma);
        if (rol is null)
        {
            rol = new Rol { InstitucionId = null, Nombre = Sembrador.RolAdminPlataforma, EsAdmin = false };
            db.Roles.Add(rol);
            await db.SaveChangesAsync();
        }
        return rol.Id;
    }

    [Fact]
    public async Task Crea_la_cuenta_con_rol_de_plataforma_y_clave_temporal()
    {
        var rolId = await AsegurarRolPlataforma();
        var correo = Correo("segunda");

        var r = await Plataforma().PostAsJsonAsync("/plataforma/usuarios", new Crear(correo, "Segunda plataforma"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creada = (await r.Content.ReadFromJsonAsync<Creada>())!;
        Assert.True(creada.Id > 0);
        Assert.False(string.IsNullOrWhiteSpace(creada.ClaveTemporal));

        await using var db = new DatosTenant(pg).Admin();
        var u = await db.Usuarios.AsNoTracking().Include(x => x.Roles).SingleAsync(x => x.Id == creada.Id);
        Assert.Null(u.InstitucionId);           // cuenta de plataforma
        Assert.Equal(correo, u.Correo);
        Assert.True(u.DebeCambiarClave);        // obliga a cambiar la clave temporal
        Assert.True(u.Activo);
        Assert.Equal(rolId, u.Roles.Single().RolId);
        Assert.Null(u.Roles.Single().InstitucionId);

        // Bitacora tras el commit, con el actor y sin la clave.
        var b = await db.Bitacora.AsNoTracking().SingleAsync(x => x.Accion == "usuario_plataforma_creado" && x.EntidadId == creada.Id.ToString());
        Assert.Null(b.InstitucionId);
        Assert.Equal(ActorPlataforma, b.UsuarioId);
        Assert.DoesNotContain(creada.ClaveTemporal, (b.ValorAnterior ?? "") + (b.ValorNuevo ?? ""));
    }

    [Fact]
    public async Task Correo_duplicado_responde_409_ignorando_mayusculas()
    {
        await AsegurarRolPlataforma();
        var correo = Correo("dup");

        Assert.Equal(HttpStatusCode.Created,
            (await Plataforma().PostAsJsonAsync("/plataforma/usuarios", new Crear(correo, "Uno"))).StatusCode);
        // El correo se normaliza a minusculas: el mismo en mayusculas tambien choca (indice unico NULLS NOT DISTINCT).
        var r = await Plataforma().PostAsJsonAsync("/plataforma/usuarios", new Crear(correo.ToUpperInvariant(), "Dos"));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Theory]
    [InlineData("", "Nombre")]              // correo vacio
    [InlineData("no-es-correo", "Nombre")]  // correo invalido
    [InlineData("valido@plataforma.test", "")] // nombre vacio
    [InlineData("valido@plataforma.test", "   ")] // nombre en blanco
    public async Task Rechaza_datos_invalidos_con_400(string correo, string nombre)
    {
        await AsegurarRolPlataforma();
        var r = await Plataforma().PostAsJsonAsync("/plataforma/usuarios", new Crear(correo, nombre));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Una_sesion_de_institucion_no_crea_cuentas_de_plataforma()
    {
        await AsegurarRolPlataforma();
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plat-inst");
        var admin = await d.Usuario(inst, "adm@plat-inst.test", admin: true);

        // Sesion de institucion, aun declarando el rol admin_plataforma: la politica exige sesion SIN institucion.
        var c = d.Cliente(admin, inst);
        c.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await c.PostAsJsonAsync("/plataforma/usuarios", new Crear(Correo("x"), "X"))).StatusCode);

        // Plataforma autenticada pero SIN el rol admin_plataforma tampoco.
        var sinRol = new FabricaApi(pg.CadenaApp).CreateClient();
        sinRol.DefaultRequestHeaders.Add("X-Usuario", "920099");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await sinRol.PostAsJsonAsync("/plataforma/usuarios", new Crear(Correo("y"), "Y"))).StatusCode);
    }

    [Fact]
    public async Task La_cuenta_creada_habilita_la_doble_aprobacion_de_un_parametro_nacional()
    {
        await AsegurarRolPlataforma();

        // La segunda cuenta de plataforma, creada por el endpoint.
        var creada = (await (await Plataforma().PostAsJsonAsync("/plataforma/usuarios", new Crear(Correo("aprobador"), "Aprobador")))
            .Content.ReadFromJsonAsync<Creada>())!;

        var codigo = "PLATDOS_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var monto = new { codigo, tipo = "Monto", valor = new { monto = "100.00" }, vigenteDesde = "2027-01-01", norma = "Decreto de prueba" };

        // Propone la cuenta 1 (ActorPlataforma); aprueba la cuenta 2 (creada): al ser distintas, el 4-ojos lo permite.
        var prop = await Plataforma(ActorPlataforma).PostAsJsonAsync("/plataforma/planillas/parametros", monto);
        Assert.Equal(HttpStatusCode.Created, prop.StatusCode);
        var id = (await prop.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var apr = await Plataforma(creada.Id).PostAsync($"/plataforma/planillas/parametros/{id}/aprobar", null);
        Assert.Equal(HttpStatusCode.OK, apr.StatusCode);
    }
}
