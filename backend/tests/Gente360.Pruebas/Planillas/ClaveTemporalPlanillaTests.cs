using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 28, revision final: una clave temporal (que la administracion conoce) nunca habilita planilla ni la custodia.
/// El servidor lo hace cumplir por su cuenta (no depende del claim debe_cambiar_clave): mientras DebeCambiarClave,
/// AutorizacionServicio niega todo recurso reservado y la activacion del modulo rechaza a esa persona como custodia.
/// </summary>
public class ClaveTemporalPlanillaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const long ActorPlataforma = 900001;
    private const string ClaveNueva = "Clave-Propia-Segura-2026";
    private record CrearRol(string Nombre, bool EsAdmin, string[] Permisos);
    private record CreadoDto(long Id);
    private record CrearUsuario(string Correo, string Nombre, long[] RolIds);
    private record UsuarioCreado(long Id, string ClaveTemporal);
    private record ClaveReseteada(string ClaveTemporal);
    private record CambiarClave(string ClaveActual, string ClaveNueva);
    private record Activacion(bool Activo, string[]? Custodios);
    private record Fallo(string? Correo, string? Motivo);
    private record LoginResp(bool RequiereMfa, string? Reto, string? Token);

    private static async Task ActivarModulo(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"expediente\", \"planillas\"]'::jsonb WHERE id = {0}", inst);
    }

    /// <summary>Siembra (o restituye) la confirmacion vigente directo en BD: aisla la regla de AutorizacionServicio.</summary>
    private static async Task Confirmado(DatosTenant d, long inst, long usuario, long custodio, string accion = "ver")
    {
        await using var db = d.Admin();
        var fila = await db.AccesosReservados.SingleOrDefaultAsync(a => a.InstitucionId == inst && a.UsuarioId == usuario
            && a.Recurso == RecursosReservados.Planilla && a.Accion == accion);
        if (fila is null)
            db.AccesosReservados.Add(fila = new AccesoReservado
            {
                InstitucionId = inst, UsuarioId = usuario, Recurso = RecursosReservados.Planilla, Accion = accion,
                ConfirmadoPor = custodio, ConfirmadoEn = DateTimeOffset.UtcNow,
            });
        fila.Estado = EstadoAccesoReservado.Confirmado;
        fila.MotivoSuspension = null;
        await db.SaveChangesAsync();
    }

    /// <summary>Camino real de la persona: ingresa con la clave temporal (JWT) y la cambia en POST /me/clave.</summary>
    private async Task CambiarClaveReal(string codigoInst, string correo, string temporal)
    {
        using var fabrica = new FabricaApiJwt(pg.CadenaApp);
        var c = fabrica.CreateClient();
        var login = await c.PostAsJsonAsync("/auth/login", new { correo, contrasena = temporal, codigoInstitucion = codigoInst });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<LoginResp>())!.Token!;
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/me/clave", new CambiarClave(temporal, ClaveNueva))).StatusCode);
    }

    private static Task<HttpResponseMessage> Estado(DatosTenant d, long usuario, long inst) =>
        d.Cliente(usuario, inst).GetAsync("/planillas/estado");

    private static async Task<string[]> MisPermisos(DatosTenant d, long usuario, long inst) =>
        (await d.Cliente(usuario, inst).GetFromJsonAsync<string[]>("/me/permisos"))!;

    [Fact]
    public async Task Usuario_creado_con_clave_temporal_y_acceso_confirmado_recibe_403_hasta_cambiarla()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ctp-crear");
        await ActivarModulo(d, inst);
        var admin = await d.Usuario(inst, "adm@ctp-crear.test", admin: true);
        var custodio = await d.Custodio(inst, "cus@ctp-crear.test");
        var c = d.Cliente(admin, inst);

        var rolR = await c.PostAsJsonAsync("/roles", new CrearRol("Analista planilla", false, ["planilla.ver"]));
        Assert.Equal(HttpStatusCode.Created, rolR.StatusCode);
        var rol = (await rolR.Content.ReadFromJsonAsync<CreadoDto>())!.Id;
        var alta = await c.PostAsJsonAsync("/usuarios", new CrearUsuario("nuevo@ctp-crear.test", "Nuevo", [rol]));
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var creado = (await alta.Content.ReadFromJsonAsync<UsuarioCreado>())!;
        await Confirmado(d, inst, creado.Id, custodio);

        // Quien administra conoce la clave temporal: con ella no se entra a planilla, aunque haya rol y confirmacion.
        Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, creado.Id, inst)).StatusCode);
        Assert.DoesNotContain(await MisPermisos(d, creado.Id, inst), p => p.StartsWith("planilla.", StringComparison.Ordinal));

        // La persona cambia su clave (/me/clave): ahora si.
        await CambiarClaveReal("ctp-crear", "nuevo@ctp-crear.test", creado.ClaveTemporal);
        Assert.Equal(HttpStatusCode.OK, (await Estado(d, creado.Id, inst)).StatusCode);
        Assert.Contains("planilla.ver", await MisPermisos(d, creado.Id, inst));
    }

    [Fact]
    public async Task Reconfirmar_tras_restablecer_clave_no_habilita_mientras_deba_cambiarla()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ctp-reset");
        await ActivarModulo(d, inst);
        var admin = await d.Usuario(inst, "adm@ctp-reset.test", admin: true);
        var custodio = await d.Custodio(inst, "cus@ctp-reset.test");
        var analista = await d.UsuarioPlanilla(inst, "ana@ctp-reset.test", "ver");
        Assert.Equal(HttpStatusCode.OK, (await Estado(d, analista, inst)).StatusCode);

        var reset = await d.Cliente(admin, inst).PostAsync($"/usuarios/{analista}/reset-clave", null);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        var temporal = (await reset.Content.ReadFromJsonAsync<ClaveReseteada>())!.ClaveTemporal;

        // Una custodia reconfirma de inmediato (sembrado directo: aisla la regla de autorizacion del endpoint de custodia).
        await Confirmado(d, inst, analista, custodio);
        Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, analista, inst)).StatusCode);
        Assert.DoesNotContain(await MisPermisos(d, analista, inst), p => p.StartsWith("planilla.", StringComparison.Ordinal));

        await CambiarClaveReal("ctp-reset", "ana@ctp-reset.test", temporal);
        Assert.Equal(HttpStatusCode.OK, (await Estado(d, analista, inst)).StatusCode);
    }

    [Fact]
    public async Task Activar_planillas_con_custodio_con_clave_temporal_responde_422_con_su_correo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ctp-cust");
        await d.Usuario(inst, "c1@ctp-cust.test");
        var c2 = await d.Usuario(inst, "c2@ctp-cust.test");
        await using (var db = d.Admin())
            await db.Usuarios.Where(u => u.Id == c2).ExecuteUpdateAsync(s => s.SetProperty(u => u.DebeCambiarClave, true));

        var p = new FabricaApi(pg.CadenaApp).CreateClient();
        p.DefaultRequestHeaders.Add("X-Usuario", ActorPlataforma.ToString());
        p.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        var r = await p.PutAsJsonAsync($"/plataforma/instituciones/{inst}/modulos/planillas",
            new Activacion(true, ["c1@ctp-cust.test", "c2@ctp-cust.test"]));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var f = (await r.Content.ReadFromJsonAsync<Fallo>())!;
        Assert.Equal("c2@ctp-cust.test", f.Correo);
        Assert.Contains("clave temporal", f.Motivo);
        Assert.DoesNotContain("c1@ctp-cust.test", await r.Content.ReadAsStringAsync());
        await using (var db = d.Admin())
        {
            Assert.False(await db.CustodiosAcceso.AnyAsync(c => c.InstitucionId == inst));
            var modulos = await db.Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.ModulosJson).SingleAsync();
            Assert.False(Gente360.Dominio.Instituciones.ModulosInstitucion.Activo(modulos, "planillas"));
        }
    }
}
