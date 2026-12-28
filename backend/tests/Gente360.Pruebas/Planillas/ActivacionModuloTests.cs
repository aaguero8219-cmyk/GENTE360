using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 28, activacion del modulo de planillas: solo la plataforma lo activa/desactiva (con dos custodias aptas), el filtro
/// RequiereModulo bloquea todo /planillas con el modulo inactivo y activar no otorga permisos a nadie.
/// </summary>
public class ActivacionModuloTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const long ActorPlataforma = 900001;
    private record Activacion(bool Activo, string[]? Custodios);
    private record Fallo(string? Correo, string? Motivo);
    private record EstadoDto(bool ModuloActivo, bool Ver, bool Calcular, bool Configurar, bool Revisar);
    private record AltaInst(string Nombre, string Tipo, string PaqueteNormativo, string? ModulosJson);

    private HttpClient Plataforma()
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", ActorPlataforma.ToString());
        c.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        return c;
    }

    private Task<HttpResponseMessage> Activar(long inst, bool activo, params string[] custodios) =>
        Plataforma().PutAsJsonAsync($"/plataforma/instituciones/{inst}/modulos/planillas",
            new Activacion(activo, custodios.Length == 0 ? null : custodios));

    private static async Task Modulos(DatosTenant d, long inst, string json)
    {
        await using var db = d.Admin();
        await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = {0}::jsonb WHERE id = {1}", json, inst);
    }

    private static async Task<string> ModulosDe(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.ModulosJson).SingleAsync();
    }

    private static async Task<List<CustodioAcceso>> Custodias(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.CustodiosAcceso.AsNoTracking().Where(c => c.InstitucionId == inst).OrderBy(c => c.Id).ToListAsync();
    }

    private static Task<HttpResponseMessage> Estado(DatosTenant d, long usuario, long inst) =>
        d.Cliente(usuario, inst).GetAsync("/planillas/estado");

    [Fact]
    public async Task Modulo_inactivo_responde_403_aunque_haya_permiso_confirmado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-inactivo");
        var analista = await d.UsuarioPlanilla(inst, "ana@act-inactivo.test", "ver");

        var r = await Estado(d, analista, inst);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("m\u00f3dulo", await r.Content.ReadAsStringAsync());

        await Modulos(d, inst, "[\"expediente\", \"planillas\"]");
        var ok = await Estado(d, analista, inst);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var e = (await ok.Content.ReadFromJsonAsync<EstadoDto>())!;
        Assert.Equal(new EstadoDto(true, true, false, false, false), e);
    }

    [Fact]
    public async Task Admin_con_planilla_ver_sin_confirmacion_recibe_403_con_modulo_activo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-admin");
        await Modulos(d, inst, "[\"planillas\"]");
        var admin = await d.Usuario(inst, "adm@act-admin.test", admin: true, ("planilla", "ver"));

        Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, admin, inst)).StatusCode);
        // La plataforma (sin institucion) tampoco entra al grupo.
        Assert.Equal(HttpStatusCode.Forbidden, (await Plataforma().GetAsync("/planillas/estado")).StatusCode);
    }

    [Fact]
    public async Task Activar_exige_dos_custodios_distintos_y_aptos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-cust");
        var otra = await d.Institucion("act-cust-otra");
        var c1 = await d.Usuario(inst, "c1@act-cust.test");
        var c2 = await d.Usuario(inst, "c2@act-cust.test");
        var c3 = await d.Usuario(inst, "c3@act-cust.test");
        await d.Usuario(inst, "adm@act-cust.test", admin: true);
        await d.Usuario(inst, "edi@act-cust.test", permisos: ("usuarios", "editar"));
        await d.Usuario(otra, "ext@act-cust-otra.test");

        // Cantidad y duplicados: 400.
        Assert.Equal(HttpStatusCode.BadRequest, (await Activar(inst, true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Activar(inst, true, "c1@act-cust.test")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Activar(inst, true, "c1@act-cust.test", " C1@act-cust.test ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Activar(inst, true, "c1@act-cust.test", "c2@act-cust.test", "c3@act-cust.test")).StatusCode);

        // No aptos: 422 con el correo que fallo y la regla, sin otros datos.
        foreach (var (correo, regla) in new[]
                 {
                     ("adm@act-cust.test", "administraci\u00f3n"),
                     ("edi@act-cust.test", "roles o usuarios"),
                     ("ext@act-cust-otra.test", "no existe"),
                     ("nadie@act-cust.test", "no existe"),
                 })
        {
            var r = await Activar(inst, true, "c1@act-cust.test", correo);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
            var f = (await r.Content.ReadFromJsonAsync<Fallo>())!;
            Assert.Equal(correo, f.Correo);
            Assert.Contains(regla, f.Motivo);
            var cuerpo = await r.Content.ReadAsStringAsync();
            Assert.DoesNotContain("c1@act-cust.test", cuerpo);
        }
        Assert.False(ModulosInstitucion.Activo(await ModulosDe(d, inst), "planillas"));
        Assert.Empty(await Custodias(d, inst));

        // Dos aptos: activa y designa.
        var ok = await Activar(inst, true, "c1@act-cust.test", "C2@act-cust.test");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.True(ModulosInstitucion.Activo(await ModulosDe(d, inst), "planillas"));
        var vigentes = await Custodias(d, inst);
        Assert.Equal(new[] { c1, c2 }.Order(), vigentes.Select(c => c.UsuarioId).Order());
        Assert.All(vigentes, c => Assert.Equal((RecursosReservados.Planilla, ActorPlataforma, (DateTimeOffset?)null), (c.Recurso, c.DesignadoPor, c.RetiradoEn)));
        await using (var db = d.Admin())
        {
            var b = await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == inst && x.Accion == "modulo_activado").ToListAsync();
            var entrada = Assert.Single(b);
            Assert.Equal(ActorPlataforma, entrada.UsuarioId);
            Assert.DoesNotContain("@", entrada.ValorAnterior ?? "");
        }

        // Redesignacion: se conserva la custodia que sigue (misma fila), se retira la que sale y se agrega la nueva.
        var fila1 = vigentes.Single(c => c.UsuarioId == c1).Id;
        Assert.Equal(HttpStatusCode.OK, (await Activar(inst, true, "c1@act-cust.test", "c3@act-cust.test")).StatusCode);
        var despues = await Custodias(d, inst);
        Assert.Equal(new[] { c1, c3 }.Order(), despues.Where(c => c.RetiradoEn == null).Select(c => c.UsuarioId).Order());
        Assert.Equal(fila1, despues.Single(c => c.UsuarioId == c1 && c.RetiradoEn == null).Id);
        Assert.NotNull(despues.Single(c => c.UsuarioId == c2).RetiradoEn);
        Assert.True(ModulosInstitucion.Activo(await ModulosDe(d, inst), "planillas"));
    }

    [Fact]
    public async Task Candidato_con_rol_planilla_no_puede_ser_custodia()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-rolpl");
        await d.Usuario(inst, "c1@act-rolpl.test");
        await d.Usuario(inst, "pla@act-rolpl.test", permisos: ("planilla", "ver"));

        var r = await Activar(inst, true, "c1@act-rolpl.test", "pla@act-rolpl.test");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var f = (await r.Content.ReadFromJsonAsync<Fallo>())!;
        Assert.Equal("pla@act-rolpl.test", f.Correo);
        Assert.Equal("Tiene un rol con acceso a planilla: quien custodia no puede recibir ese acceso.", f.Motivo);
        Assert.Empty(await Custodias(d, inst));
        Assert.False(ModulosInstitucion.Activo(await ModulosDe(d, inst), "planillas"));
    }

    /// <summary>Fila Confirmado sembrada directamente (de una epoca en que la persona tenia el rol), confirmada por otra.</summary>
    private static async Task SembrarConfirmado(DatosTenant d, long inst, long usuario, long confirmadoPor, params string[] acciones)
    {
        await using var db = d.Admin();
        foreach (var accion in acciones)
            db.AccesosReservados.Add(new AccesoReservado
            {
                InstitucionId = inst, UsuarioId = usuario, Recurso = RecursosReservados.Planilla, Accion = accion,
                Estado = EstadoAccesoReservado.Confirmado, ConfirmadoPor = confirmadoPor, ConfirmadoEn = DateTimeOffset.UtcNow,
            });
        await db.SaveChangesAsync();
    }

    private static async Task<List<AccesoReservado>> AccesosDe(DatosTenant d, long usuario)
    {
        await using var db = d.Admin();
        return await db.AccesosReservados.AsNoTracking().Where(a => a.UsuarioId == usuario).OrderBy(a => a.Accion).ToListAsync();
    }

    private static async Task<int> SuspendidosEnBitacora(DatosTenant d, long inst, long usuario)
    {
        await using var db = d.Admin();
        return await db.Bitacora.CountAsync(b => b.InstitucionId == inst && b.Accion == "acceso_reservado_suspendido"
            && b.EntidadId == usuario.ToString());
    }

    [Fact]
    public async Task Candidato_con_rol_inactivo_con_planilla_tampoco_puede_ser_custodia()
    {
        // Criterio estricto de H2: cuenta cualquier rol asignado, activo o no (un rol inactivo se puede reactivar).
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-rolin");
        await d.Usuario(inst, "c1@act-rolin.test");
        var pla = await d.Usuario(inst, "pla@act-rolin.test", permisos: ("planilla", "ver"));
        await using (var db = d.Admin())
        {
            var rolId = await db.UsuarioRoles.Where(ur => ur.UsuarioId == pla).Select(ur => ur.RolId).SingleAsync();
            await db.Roles.Where(r => r.Id == rolId).ExecuteUpdateAsync(s => s.SetProperty(r => r.Activo, false));
        }

        var r = await Activar(inst, true, "c1@act-rolin.test", "pla@act-rolin.test");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var f = (await r.Content.ReadFromJsonAsync<Fallo>())!;
        Assert.Equal("pla@act-rolin.test", f.Correo);
        Assert.Equal("Tiene un rol con acceso a planilla: quien custodia no puede recibir ese acceso.", f.Motivo);
        Assert.Empty(await Custodias(d, inst));
    }

    [Fact]
    public async Task Si_la_activacion_falla_despues_de_suspender_todo_se_revierte()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-rollb");
        var c1 = await d.Usuario(inst, "c1@act-rollb.test");
        await d.Usuario(inst, "c2@act-rollb.test");
        var otro = await d.Usuario(inst, "otro@act-rollb.test");
        await SembrarConfirmado(d, inst, c1, otro, "calcular", "ver");

        // Falla simulada en el UPDATE de modulos, que corre DESPUES de la suspension de H3 y antes del commit.
        var fn = $"g360_falla_modulos_{inst}";
        await SqlAdmin(d, $@"CREATE OR REPLACE FUNCTION {fn}() RETURNS trigger AS $$
BEGIN IF NEW.id = {inst} THEN RAISE EXCEPTION 'falla simulada'; END IF; RETURN NEW; END $$ LANGUAGE plpgsql;
CREATE TRIGGER {fn} BEFORE UPDATE ON institucion FOR EACH ROW EXECUTE FUNCTION {fn}();");
        try
        {
            HttpResponseMessage? r = null;
            Exception? error = null;
            try { r = await Activar(inst, true, "c1@act-rollb.test", "c2@act-rollb.test"); }
            catch (Exception e) { error = e; /* la excepcion de la BD puede llegar sin envolver al cliente de prueba */ }
            // La falla debe ser la simulada (no una validacion previa que impida llegar a la suspension).
            if (r is not null) Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
            else Assert.Contains("falla simulada", error!.ToString());
        }
        finally { await SqlAdmin(d, $"DROP TRIGGER IF EXISTS {fn} ON institucion; DROP FUNCTION IF EXISTS {fn}();"); }

        // La transaccion se revirtio: las filas de la designada siguen Confirmado, sin custodias, sin bitacora de suspension.
        var filas = await AccesosDe(d, c1);
        Assert.Equal(2, filas.Count);
        Assert.All(filas, f => Assert.Equal((EstadoAccesoReservado.Confirmado, (string?)null), (f.Estado, f.MotivoSuspension)));
        Assert.Empty(await Custodias(d, inst));
        Assert.Equal(0, await SuspendidosEnBitacora(d, inst, c1));
        Assert.False(ModulosInstitucion.Activo(await ModulosDe(d, inst), "planillas"));
    }

    private static async Task SqlAdmin(DatosTenant d, string sql)
    {
        await using var db = d.Admin();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    [Fact]
    public async Task Designar_custodia_suspende_sus_accesos_propios()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-limpia");
        var c1 = await d.Usuario(inst, "c1@act-limpia.test");
        await d.Usuario(inst, "c2@act-limpia.test");
        var c3 = await d.Usuario(inst, "c3@act-limpia.test");
        var otro = await d.Usuario(inst, "otro@act-limpia.test");
        await SembrarConfirmado(d, inst, c1, otro, "calcular", "ver");
        await SembrarConfirmado(d, inst, c3, otro, "ver");

        Assert.Equal(HttpStatusCode.OK, (await Activar(inst, true, "c1@act-limpia.test", "c2@act-limpia.test")).StatusCode);

        var filas = await AccesosDe(d, c1);
        Assert.Equal(2, filas.Count);
        Assert.All(filas, f => Assert.Equal((EstadoAccesoReservado.Suspendido, "Designaci\u00f3n como custodia"), (f.Estado, f.MotivoSuspension)));
        Assert.Equal(2, await SuspendidosEnBitacora(d, inst, c1));
        // Quien no fue designada conserva su acceso.
        Assert.Equal(EstadoAccesoReservado.Confirmado, Assert.Single(await AccesosDe(d, c3)).Estado);
        Assert.Equal(0, await SuspendidosEnBitacora(d, inst, c3));

        // Redesignacion: la que entra tambien queda limpia.
        Assert.Equal(HttpStatusCode.OK, (await Activar(inst, true, "c1@act-limpia.test", "c3@act-limpia.test")).StatusCode);
        var f3 = Assert.Single(await AccesosDe(d, c3));
        Assert.Equal((EstadoAccesoReservado.Suspendido, "Designaci\u00f3n como custodia"), (f3.Estado, f3.MotivoSuspension));
        Assert.Equal(1, await SuspendidosEnBitacora(d, inst, c3));
        Assert.Equal(2, await SuspendidosEnBitacora(d, inst, c1));
    }

    [Fact]
    public async Task Activar_no_otorga_permisos_a_nadie()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-sinperm");
        var c1 = await d.Usuario(inst, "c1@act-sinperm.test");
        var c2 = await d.Usuario(inst, "c2@act-sinperm.test");
        var admin = await d.Usuario(inst, "adm@act-sinperm.test", admin: true);

        async Task<(int, int, int)> Conteos()
        {
            await using var db = d.Admin();
            return (await db.UsuarioRoles.CountAsync(x => x.InstitucionId == inst),
                await db.RolPermisos.CountAsync(x => x.InstitucionId == inst),
                await db.AccesosReservados.CountAsync(x => x.InstitucionId == inst));
        }
        var antes = await Conteos();

        Assert.Equal(HttpStatusCode.OK, (await Activar(inst, true, "c1@act-sinperm.test", "c2@act-sinperm.test")).StatusCode);

        Assert.Equal(antes, await Conteos());
        Assert.Equal(0, antes.Item3);
        foreach (var u in new[] { c1, c2, admin })
        {
            var permisos = (await d.Cliente(u, inst).GetFromJsonAsync<string[]>("/me/permisos"))!;
            Assert.DoesNotContain(permisos, p => p.StartsWith("planilla.", StringComparison.Ordinal));
            Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, u, inst)).StatusCode);
        }
    }

    private record CambioModulos(string[] Modulos);

    [Fact]
    public async Task Institucion_no_puede_activar_ni_desactivar_planillas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-inst-no");
        var admin = await d.Usuario(inst, "adm@act-inst-no.test", admin: true);
        await d.Usuario(inst, "c1@act-inst-no.test");
        await d.Usuario(inst, "c2@act-inst-no.test");
        await Modulos(d, inst, "[\"expediente\"]");
        var c = d.Cliente(admin, inst);

        var activar = await c.PutAsJsonAsync("/parametrizacion/modulos", new[] { "expediente", "planillas" });
        Assert.Equal(HttpStatusCode.Conflict, activar.StatusCode);
        Assert.False(ModulosInstitucion.Activo(await ModulosDe(d, inst), "planillas"));

        Assert.Equal(HttpStatusCode.OK, (await Activar(inst, true, "c1@act-inst-no.test", "c2@act-inst-no.test")).StatusCode);
        var desactivar = await c.PutAsJsonAsync("/parametrizacion/modulos", new[] { "expediente" });
        Assert.Equal(HttpStatusCode.Conflict, desactivar.StatusCode);
        Assert.True(ModulosInstitucion.Activo(await ModulosDe(d, inst), "planillas"));

        // El endpoint de plataforma no admite a un usuario de institucion.
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync($"/plataforma/instituciones/{inst}/modulos/planillas",
            new Activacion(false, null))).StatusCode);
        Assert.True(ModulosInstitucion.Activo(await ModulosDe(d, inst), "planillas"));
    }

    [Fact]
    public async Task Institucion_si_puede_cambiar_los_otros_modulos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-inst-si");
        var admin = await d.Usuario(inst, "adm@act-inst-si.test", admin: true);
        await d.Usuario(inst, "c1@act-inst-si.test");
        await d.Usuario(inst, "c2@act-inst-si.test");
        await Modulos(d, inst, "[\"expediente\"]");
        var c = d.Cliente(admin, inst);

        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/parametrizacion/modulos", new[] { "expediente", "vacaciones" })).StatusCode);
        Assert.True(ModulosInstitucion.Activo(await ModulosDe(d, inst), "vacaciones"));

        Assert.Equal(HttpStatusCode.OK, (await Activar(inst, true, "c1@act-inst-si.test", "c2@act-inst-si.test")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await c.PutAsJsonAsync("/parametrizacion/modulos", new[] { "expediente", "planillas", "reportes" })).StatusCode);
        var m = await ModulosDe(d, inst);
        Assert.True(ModulosInstitucion.Activo(m, "planillas"));
        Assert.True(ModulosInstitucion.Activo(m, "reportes"));
        Assert.False(ModulosInstitucion.Activo(m, "vacaciones"));
    }

    [Fact]
    public async Task Desactivar_conserva_datos_y_reactivar_los_muestra()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-desact");
        await d.Usuario(inst, "c1@act-desact.test");
        await d.Usuario(inst, "c2@act-desact.test");
        var analista = await d.UsuarioPlanilla(inst, "ana@act-desact.test", "ver", "calcular");
        Assert.Equal(HttpStatusCode.OK, (await Activar(inst, true, "c1@act-desact.test", "c2@act-desact.test")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Estado(d, analista, inst)).StatusCode);
        var custodiasAntes = (await Custodias(d, inst)).Where(c => c.RetiradoEn == null).Select(c => c.Id).ToList();

        Assert.Equal(HttpStatusCode.OK, (await Activar(inst, false)).StatusCode);

        Assert.False(ModulosInstitucion.Activo(await ModulosDe(d, inst), "planillas"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, analista, inst)).StatusCode);
        Assert.Equal(custodiasAntes, (await Custodias(d, inst)).Where(c => c.RetiradoEn == null).Select(c => c.Id).ToList());
        await using (var db = d.Admin())
        {
            Assert.Equal(2, await db.AccesosReservados.CountAsync(a => a.InstitucionId == inst && a.UsuarioId == analista
                && a.Estado == EstadoAccesoReservado.Confirmado));
            Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "modulo_desactivado"));
        }

        // Reactivar con las mismas custodias: los accesos confirmados vuelven a verse.
        Assert.Equal(HttpStatusCode.OK, (await Activar(inst, true, "c1@act-desact.test", "c2@act-desact.test")).StatusCode);
        var e = (await (await Estado(d, analista, inst)).Content.ReadFromJsonAsync<EstadoDto>())!;
        Assert.Equal(new EstadoDto(true, true, true, false, false), e);
        Assert.Equal(custodiasAntes, (await Custodias(d, inst)).Where(c => c.RetiradoEn == null).Select(c => c.Id).ToList());
    }

    [Fact]
    public async Task Json_de_modulos_invalido_equivale_a_inactivo()
    {
        Assert.False(ModulosInstitucion.Activo("no es json", "planillas"));
        Assert.False(ModulosInstitucion.Activo("", "planillas"));
        Assert.False(ModulosInstitucion.Activo(null, "planillas"));
        Assert.False(ModulosInstitucion.Activo("{\"planillas\": true}", "planillas"));
        Assert.False(ModulosInstitucion.Activo("\"planillas\"", "planillas"));
        Assert.False(ModulosInstitucion.Activo("[\"Planillas\"]", "planillas"));
        Assert.False(ModulosInstitucion.Activo("[1, null, {\"planillas\": 1}]", "planillas"));
        Assert.True(ModulosInstitucion.Activo("[1, \"planillas\"]", "planillas"));

        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-json");
        var analista = await d.UsuarioPlanilla(inst, "ana@act-json.test", "ver");
        foreach (var json in new[] { "{\"planillas\": true}", "\"planillas\"", "null" })
        {
            await Modulos(d, inst, json);
            Assert.Equal(HttpStatusCode.Forbidden, (await Estado(d, analista, inst)).StatusCode);
        }
    }

    [Fact]
    public async Task Alta_de_institucion_con_planillas_en_la_lista_se_rechaza()
    {
        var p = Plataforma();
        var mal = await p.PostAsJsonAsync("/plataforma/instituciones",
            new AltaInst("Alta con planillas", "Publico", "x", "[\"expediente\", \"planillas\"]"));
        Assert.Equal(HttpStatusCode.BadRequest, mal.StatusCode);

        var bien = await p.PostAsJsonAsync("/plataforma/instituciones",
            new AltaInst("Alta sin planillas", "Publico", "x", "[\"expediente\", \"personas\"]"));
        Assert.Equal(HttpStatusCode.Created, bien.StatusCode);
    }

    [Fact]
    public async Task Los_ocho_modulos_existentes_no_se_bloquean()
    {
        // Solo el grupo /planillas lleva RequiereModulo, y solo con la clave "planillas".
        using var fabrica = new FabricaApi(pg.CadenaApp);
        _ = fabrica.CreateClient();
        var endpoints = fabrica.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var conModulo = endpoints.Where(e => e.Metadata.GetMetadata<ModuloRequerido>() is not null).ToList();
        Assert.NotEmpty(conModulo);
        Assert.All(conModulo, e =>
        {
            Assert.StartsWith("/planillas", e.RoutePattern.RawText, StringComparison.Ordinal);
            Assert.Equal("planillas", e.Metadata.GetMetadata<ModuloRequerido>()!.Clave);
        });
        Assert.Contains(endpoints, e => e.RoutePattern.RawText == "/planillas/estado");

        // Una institucion sin ningun modulo guardado sigue usando las funciones existentes.
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-ocho");
        await Modulos(d, inst, "[]");
        var admin = await d.Usuario(inst, "adm@act-ocho.test", admin: true);
        var c = d.Cliente(admin, inst);
        foreach (var ruta in new[] { "/personas", "/me/institucion", "/parametrizacion/modulos", "/catalogos/unidades", "/roles" })
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(ruta)).StatusCode);
    }
}
