using System.Net.Http.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Inc 28, recursos reservados: tablas acceso_reservado y custodio_acceso (RLS, GRANT, restricciones), permisos planilla.*
/// sembrados, y que los cargadores del actor (ActorHelper, login) traen AccesosReservados a traves de la RLS.
/// </summary>
public class AccesosReservadosEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Clave = "Clave-Segura-123";
    private record LoginResp(bool RequiereMfa, string? Reto, string? Token);

    private static async Task Confirmar(DatosTenant d, long inst, long usuario, long confirmador, string accion,
        EstadoAccesoReservado estado = EstadoAccesoReservado.Confirmado)
    {
        await using var db = d.Admin();
        db.AccesosReservados.Add(new AccesoReservado
        {
            InstitucionId = inst, UsuarioId = usuario, Recurso = "planilla", Accion = accion, Estado = estado,
            ConfirmadoPor = confirmador, ConfirmadoEn = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<NpgsqlConnection> ComoApp(string cadenaApp, long inst)
    {
        var cn = new NpgsqlConnection(cadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn);
        set.Parameters.AddWithValue("i", inst.ToString());
        await set.ExecuteScalarAsync();
        return cn;
    }

    [Fact]
    public async Task Los_cuatro_permisos_planilla_estan_en_el_catalogo()
    {
        await using var db = new DatosTenant(pg).Admin();
        var acciones = await db.Permisos.Where(p => p.Recurso == "planilla").Select(p => p.Accion).OrderBy(a => a).ToListAsync();
        Assert.Equal(["calcular", "configurar", "revisar", "ver"], acciones);
    }

    [Fact]
    public async Task Nadie_se_confirma_a_si_mismo_y_no_hay_duplicados()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ar-check");
        var u = await d.Usuario(inst, "u@archeck.test", permisos: ("planilla", "ver"));
        var c = await d.Usuario(inst, "c@archeck.test");

        var auto = await Assert.ThrowsAsync<DbUpdateException>(() => Confirmar(d, inst, u, u, "ver"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, ((PostgresException)auto.InnerException!).SqlState);

        await Confirmar(d, inst, u, c, "ver");
        var dup = await Assert.ThrowsAsync<DbUpdateException>(() => Confirmar(d, inst, u, c, "ver"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)dup.InnerException!).SqlState);
    }

    [Fact]
    public async Task Un_solo_custodio_vigente_por_usuario_y_recurso()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ar-cust");
        var u = await d.Usuario(inst, "u@arcust.test");
        var a = await d.Usuario(inst, "a@arcust.test", admin: true);
        CustodioAcceso Nuevo() => new() { InstitucionId = inst, UsuarioId = u, Recurso = "planilla", DesignadoPor = a, DesignadoEn = DateTimeOffset.UtcNow };

        await using (var db = d.Admin()) { db.CustodiosAcceso.Add(Nuevo()); await db.SaveChangesAsync(); }
        await using (var db = d.Admin())
        {
            db.CustodiosAcceso.Add(Nuevo());
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)ex.InnerException!).SqlState);
        }
        await using (var db = d.Admin())
        {
            await db.CustodiosAcceso.Where(x => x.UsuarioId == u).ExecuteUpdateAsync(s => s.SetProperty(x => x.RetiradoEn, DateTimeOffset.UtcNow));
            db.CustodiosAcceso.Add(Nuevo()); // retirado el anterior, se puede volver a designar
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.CustodiosAcceso.CountAsync(x => x.UsuarioId == u));
        }
    }

    [Fact]
    public async Task Rls_aisla_y_la_app_no_borra_custodios()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("ar-rls-a");
        var b = await d.Institucion("ar-rls-b");
        foreach (var inst in new[] { a, b })
        {
            var u = await d.Usuario(inst, $"u@{inst}.arrls.test");
            var c = await d.Usuario(inst, $"c@{inst}.arrls.test");
            await Confirmar(d, inst, u, c, "ver");
            await using var db = d.Admin();
            db.CustodiosAcceso.Add(new CustodioAcceso { InstitucionId = inst, UsuarioId = c, Recurso = "planilla", DesignadoPor = u, DesignadoEn = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        await using var cn = await ComoApp(pg.CadenaApp, a);
        foreach (var tabla in new[] { "acceso_reservado", "custodio_acceso" })
        {
            await using var q = new NpgsqlCommand($"SELECT count(*) FILTER (WHERE institucion_id <> {a})::int, count(*)::int FROM {tabla}", cn);
            await using var rd = await q.ExecuteReaderAsync();
            await rd.ReadAsync();
            Assert.Equal(0, rd.GetInt32(0));
            Assert.True(rd.GetInt32(1) >= 1);
        }
        await using var borrar = new NpgsqlCommand("DELETE FROM custodio_acceso", cn);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => borrar.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
    }

    [Fact]
    public async Task Me_permisos_y_jwt_traen_los_reservados_confirmados_a_traves_de_la_rls()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ar-me");
        var admin = await d.Usuario(inst, "admin@arme.test", admin: true);
        var plan = await d.Usuario(inst, "plan@arme.test", permisos: [("planilla", "ver"), ("planilla", "calcular")]);
        var custodio = await d.Usuario(inst, "cust@arme.test");
        await Confirmar(d, inst, plan, custodio, "ver");
        await Confirmar(d, inst, admin, custodio, "ver"); // admin sin el permiso en un rol: no cuenta

        Assert.Equal(["planilla.ver"], (await d.Cliente(plan, inst).GetFromJsonAsync<string[]>("/me/permisos"))!);
        Assert.Equal(["*"], (await d.Cliente(admin, inst).GetFromJsonAsync<string[]>("/me/permisos"))!);

        await using (var db = d.Admin())
            await db.Usuarios.Where(u => u.Id == plan)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.ContrasenaHash, HashContrasena.Hash(Clave)));
        using var fabrica = new FabricaApiJwt(pg.CadenaApp);
        var r = await fabrica.CreateClient().PostAsJsonAsync("/auth/login", new { correo = "plan@arme.test", contrasena = Clave, codigoInstitucion = "ar-me" });
        r.EnsureSuccessStatusCode();
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken((await r.Content.ReadFromJsonAsync<LoginResp>())!.Token!);
        Assert.True(jwt.TryGetPayloadValue<string[]>("permisos", out var permisos));
        Assert.Equal(["planilla.ver"], permisos);
    }
}
