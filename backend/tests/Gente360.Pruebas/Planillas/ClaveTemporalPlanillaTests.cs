using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Notificaciones;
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
    private record AsignarRoles(long[] RolIds);
    private record Confirmacion(long UsuarioId, string Accion, bool Verificado);
    private record Pendiente(long UsuarioId, string Accion, bool ClaveTemporal);
    private record Lista(List<Pendiente> Pendientes);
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

    private static Task<HttpResponseMessage> Confirmar(DatosTenant d, long custodio, long inst, long usuario, bool verificado = true) =>
        d.Cliente(custodio, inst).PostAprobarJsonAsync("/accesos-reservados/planilla/confirmar", new Confirmacion(usuario, "ver", verificado));

    private static async Task<Pendiente> UnicoPendiente(DatosTenant d, long custodio, long inst) =>
        Assert.Single((await d.Cliente(custodio, inst).GetFromJsonAsync<Lista>("/accesos-reservados/planilla"))!.Pendientes);

    private static async Task<AccesoReservado?> Fila(DatosTenant d, long usuario)
    {
        await using var db = d.Admin();
        return await db.AccesosReservados.AsNoTracking().SingleOrDefaultAsync(a => a.UsuarioId == usuario && a.Accion == "ver");
    }

    [Fact]
    public async Task Confirmar_cuenta_con_clave_temporal_da_409_y_cambiar_la_clave_no_da_acceso()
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

        // Quien administra conoce la clave temporal: la custodia ve el aviso y no puede confirmar.
        Assert.True((await UnicoPendiente(d, custodio, inst)).ClaveTemporal);
        Assert.Equal(HttpStatusCode.Conflict, (await Confirmar(d, custodio, inst, creado.Id)).StatusCode);
        Assert.Null(await Fila(d, creado.Id));

        // Cambiar la clave (la persona o quien conociera la temporal) no da acceso por si solo.
        await CambiarClaveReal("ctp-crear", "nuevo@ctp-crear.test", creado.ClaveTemporal);
        Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, creado.Id, inst)).StatusCode);
        Assert.False((await UnicoPendiente(d, custodio, inst)).ClaveTemporal);

        Assert.Equal(HttpStatusCode.NoContent, (await Confirmar(d, custodio, inst, creado.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Estado(d, creado.Id, inst)).StatusCode);
        Assert.Contains("planilla.ver", await MisPermisos(d, creado.Id, inst));
    }

    [Fact]
    public async Task Tras_restablecer_clave_no_se_reconfirma_y_una_confirmacion_en_carrera_se_suspende_al_cambiarla()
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
        Assert.Equal(HttpStatusCode.Conflict, (await Confirmar(d, custodio, inst, analista)).StatusCode);
        Assert.Equal(EstadoAccesoReservado.Suspendido, (await Fila(d, analista))!.Estado);

        // Fila vigente pese a la clave temporal (carrera, o dato anterior a esta regla): no habilita ni antes ni despues del cambio.
        await Confirmado(d, inst, analista, custodio);
        Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, analista, inst)).StatusCode);
        Assert.DoesNotContain(await MisPermisos(d, analista, inst), p => p.StartsWith("planilla.", StringComparison.Ordinal));
        await CambiarClaveReal("ctp-reset", "ana@ctp-reset.test", temporal);
        Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, analista, inst)).StatusCode);
        Assert.Equal(EstadoAccesoReservado.Suspendido, (await Fila(d, analista))!.Estado);

        Assert.Equal(HttpStatusCode.NoContent, (await Confirmar(d, custodio, inst, analista)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Estado(d, analista, inst)).StatusCode);
    }

    [Fact]
    public async Task Confirmar_exige_haber_verificado_con_la_persona_y_queda_en_bitacora()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ctp-verif");
        var analista = await d.Usuario(inst, "ana@ctp-verif.test", permisos: ("planilla", "ver"));
        var custodio = await d.Custodio(inst, "cus@ctp-verif.test");

        Assert.Equal(HttpStatusCode.BadRequest, (await Confirmar(d, custodio, inst, analista, verificado: false)).StatusCode);
        Assert.Null(await Fila(d, analista));

        Assert.Equal(HttpStatusCode.NoContent, (await Confirmar(d, custodio, inst, analista)).StatusCode);
        await using var db = d.Admin();
        var b = await db.Bitacora.AsNoTracking().SingleAsync(x => x.InstitucionId == inst && x.Accion == "acceso_reservado_confirmado");
        Assert.Contains("verificadoConLaPersona", b.ValorAnterior);
    }

    [Fact]
    public async Task Cambio_de_clave_ordinario_conserva_el_acceso_confirmado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ctp-ordin");
        await ActivarModulo(d, inst);
        var analista = await d.UsuarioPlanilla(inst, "ana@ctp-ordin.test", "ver");

        await CambiarClaveReal("ctp-ordin", "ana@ctp-ordin.test", StepUpHttp.Clave);

        Assert.Equal(HttpStatusCode.OK, (await Estado(d, analista, inst)).StatusCode);
    }

    [Fact]
    public async Task Aviso_de_planilla_solo_llega_a_quien_tiene_el_acceso_confirmado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ctp-aviso");
        var confirmado = await d.UsuarioPlanilla(inst, "conf@ctp-aviso.test", "configurar");
        await d.Usuario(inst, "sin@ctp-aviso.test", permisos: ("planilla", "configurar"));
        var temporal = await d.UsuarioPlanilla(inst, "tmp@ctp-aviso.test", "configurar");
        await using (var a = d.Admin())
            await a.Usuarios.Where(u => u.Id == temporal).ExecuteUpdateAsync(s => s.SetProperty(u => u.DebeCambiarClave, true));

        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var destinos = await new ResolutorDestinatarios(db).ResolverAsync(inst, new ReglaDestino.RolConPermiso("planilla", "configurar"), "parametro_nacional", "1");

        Assert.Equal([confirmado], destinos);
    }

    [Fact]
    public async Task Confirmacion_huerfana_no_revive_al_devolver_el_rol()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ctp-huerf");
        await ActivarModulo(d, inst);
        var admin = await d.Usuario(inst, "adm@ctp-huerf.test", admin: true);
        var custodio = await d.Custodio(inst, "cus@ctp-huerf.test");
        var persona = await d.Usuario(inst, "per@ctp-huerf.test");
        // El proceso cayo entre guardar los roles y limpiar: queda una confirmacion sin rol que la respalde.
        await Confirmado(d, inst, persona, custodio);
        var c = d.Cliente(admin, inst);
        var rolR = await c.PostAsJsonAsync("/roles", new CrearRol("Planilla", false, ["planilla.ver"]));
        var rol = (await rolR.Content.ReadFromJsonAsync<CreadoDto>())!.Id;
        await Confirmado(d, inst, persona, custodio);

        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{persona}/roles", new AsignarRoles([rol]))).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, persona, inst)).StatusCode);
        Assert.Null(await Fila(d, persona));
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
