using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Seguridad;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 28, custodia de accesos reservados: ninguna via de administracion (crear/editar/asignar rol, crear usuario,
/// restablecer clave) da acceso a planilla sin la confirmacion de una persona custodia apta de la misma institucion.
/// </summary>
public class CustodiaAccesosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record Crear(string Nombre, bool EsAdmin, string[] Permisos);
    private record Editar(string Nombre, bool EsAdmin, bool Activo, string[] Permisos);
    private record CreadoDto(long Id);
    private record AsignarRoles(long[] RolIds);
    private record CrearUsuario(string Correo, string Nombre, long[] RolIds);
    private record UsuarioCreado(long Id, string ClaveTemporal);
    private record Confirmacion(long UsuarioId, string Accion, bool Verificado = true);
    private record Revocacion(long UsuarioId, string? Accion, string Motivo);
    private record Pendiente(long UsuarioId, string Nombre, string Correo, string Recurso, string Accion, string Rol);
    private record Lista(List<Pendiente> Pendientes);

    /// <summary>Equivale a la compuerta de un endpoint de planilla: actor cargado como ActorHelper (app + RLS) y Puede.</summary>
    private async Task<HttpStatusCode> AccesoPlanilla(long inst, long usuario, string accion = "ver")
    {
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var u = await db.Usuarios.AsNoTracking()
            .IncluirAutorizacion()
            .SingleAsync(x => x.Id == usuario);
        return new AutorizacionServicio().Puede(u, "planilla", accion) ? HttpStatusCode.OK : HttpStatusCode.Forbidden;
    }

    private static async Task<string[]> MisPermisos(DatosTenant d, long usuario, long inst) =>
        (await d.Cliente(usuario, inst).GetFromJsonAsync<string[]>("/me/permisos"))!;

    private static async Task<long> CrearRolApi(HttpClient c, string nombre, bool esAdmin, params string[] permisos)
    {
        var r = await c.PostAsJsonAsync("/roles", new Crear(nombre, esAdmin, permisos));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<CreadoDto>())!.Id;
    }

    private static async Task<long[]> RolesDe(DatosTenant d, long usuario)
    {
        await using var db = d.Admin();
        return await db.UsuarioRoles.Where(x => x.UsuarioId == usuario).Select(x => x.RolId).ToArrayAsync();
    }

    private static Task<HttpResponseMessage> Confirmar(HttpClient c, long usuario, string accion = "ver") =>
        c.PostAprobarJsonAsync("/accesos-reservados/planilla/confirmar", new Confirmacion(usuario, accion));

    private static async Task<AccesoReservado?> Fila(DatosTenant d, long usuario, string accion = "ver")
    {
        await using var db = d.Admin();
        return await db.AccesosReservados.AsNoTracking().SingleOrDefaultAsync(a => a.UsuarioId == usuario && a.Recurso == "planilla" && a.Accion == accion);
    }

    [Fact]
    public async Task Admin_que_se_asigna_el_permiso_sigue_recibiendo_403()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-admin");
        var admin = await d.Usuario(inst, "adm@cust-admin.test", admin: true);
        var c = d.Cliente(admin, inst);
        var rolPlanilla = await CrearRolApi(c, "Planilla", false, "planilla.ver", "planilla.calcular");

        var asignar = await c.PutAsJsonAsync($"/usuarios/{admin}/roles", new AsignarRoles([.. await RolesDe(d, admin), rolPlanilla]));
        Assert.Equal(HttpStatusCode.NoContent, asignar.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, admin));
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, admin, "calcular"));
        Assert.DoesNotContain(await MisPermisos(d, admin, inst), p => p.StartsWith("planilla.", StringComparison.Ordinal));
        // Y no puede confirmarse: no es custodio (la lista y la confirmacion le dan 403).
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/accesos-reservados/planilla")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Confirmar(c, admin)).StatusCode);
        Assert.Null(await Fila(d, admin));
    }

    [Fact]
    public async Task Custodio_confirma_y_el_acceso_funciona()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-ok");
        var analista = await d.Usuario(inst, "ana@cust-ok.test", permisos: ("planilla", "ver"));
        var custodio = await d.Custodio(inst, "cus@cust-ok.test");
        var c = d.Cliente(custodio, inst);
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista));

        var lista = (await c.GetFromJsonAsync<Lista>("/accesos-reservados/planilla"))!;
        var p = Assert.Single(lista.Pendientes);
        Assert.Equal((analista, "ver", "ana@cust-ok.test"), (p.UsuarioId, p.Accion, p.Correo));

        Assert.Equal(HttpStatusCode.NoContent, (await Confirmar(c, analista)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, await AccesoPlanilla(inst, analista));
        Assert.Contains("planilla.ver", await MisPermisos(d, analista, inst));
        Assert.Empty((await c.GetFromJsonAsync<Lista>("/accesos-reservados/planilla"))!.Pendientes);
        var fila = (await Fila(d, analista))!;
        Assert.Equal((EstadoAccesoReservado.Confirmado, custodio), (fila.Estado, fila.ConfirmadoPor));
        // Ser custodio no da acceso a planilla.
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, custodio));
        await using var db = d.Admin();
        Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "acceso_reservado_confirmado" && b.EntidadId == analista.ToString()));
    }

    [Fact]
    public async Task Custodio_no_confirma_su_propio_acceso()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-propio");
        var custodio = await d.Custodio(inst, "cus@cust-propio.test", ("planilla", "ver"));

        var r = await Confirmar(d.Cliente(custodio, inst), custodio);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Null(await Fila(d, custodio));
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, custodio));
    }

    [Fact]
    public async Task Custodio_que_recibe_rol_admin_deja_de_poder_confirmar()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-rolad");
        var admin = await d.Usuario(inst, "adm@cust-rolad.test", admin: true);
        var analista = await d.Usuario(inst, "ana@cust-rolad.test", permisos: ("planilla", "ver"));
        var custodio = await d.Custodio(inst, "cus@cust-rolad.test");
        var rolesAdmin = await RolesDe(d, admin);

        // La API ya no lo permite (409: le haria perder la aptitud). Estado heredado sembrado directo en la base.
        var asignar = await d.Cliente(admin, inst).PutAsJsonAsync($"/usuarios/{custodio}/roles", new AsignarRoles(rolesAdmin));
        Assert.Equal(HttpStatusCode.Conflict, asignar.StatusCode);
        await using (var db = d.Admin())
        {
            db.UsuarioRoles.AddRange(rolesAdmin.Select(r => new UsuarioRol { UsuarioId = custodio, RolId = r, InstitucionId = inst }));
            await db.SaveChangesAsync();
        }

        var c = d.Cliente(custodio, inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await Confirmar(c, analista)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/accesos-reservados/planilla")).StatusCode);
        Assert.Null(await Fila(d, analista));

        // Tambien deja de ser apto con usuarios.editar (asigna roles) aunque no sea admin.
        var custodio2 = await d.Custodio(inst, "cus2@cust-rolad.test", ("usuarios", "editar"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Confirmar(d.Cliente(custodio2, inst), analista)).StatusCode);
        Assert.Null(await Fila(d, analista));
    }

    [Fact]
    public async Task Confirmar_sin_reautenticacion_no_aplica()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-stepup");
        var analista = await d.Usuario(inst, "ana@cust-stepup.test", permisos: ("planilla", "ver"));
        var custodio = await d.Custodio(inst, "cus@cust-stepup.test");
        var c = d.Cliente(custodio, inst);

        var sin = await c.PostAsJsonAsync("/accesos-reservados/planilla/confirmar", new Confirmacion(analista, "ver"));
        var mala = await c.PostAprobarJsonAsync("/accesos-reservados/planilla/confirmar", new Confirmacion(analista, "ver"), "Clave-Incorrecta-1");

        Assert.Equal(HttpStatusCode.BadRequest, sin.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, mala.StatusCode);
        Assert.Null(await Fila(d, analista));
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista));
    }

    [Fact]
    public async Task Restablecer_clave_suspende_el_acceso_confirmado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-reset");
        var admin = await d.Usuario(inst, "adm@cust-reset.test", admin: true);
        var analista = await d.UsuarioPlanilla(inst, "ana@cust-reset.test", "ver", "calcular");
        var custodio = await d.Custodio(inst, "cus@cust-reset.test");
        Assert.Equal(HttpStatusCode.OK, await AccesoPlanilla(inst, analista));

        var r = await d.Cliente(admin, inst).PostAsync($"/usuarios/{analista}/reset-clave", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista));
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista, "calcular"));
        Assert.Equal(EstadoAccesoReservado.Suspendido, (await Fila(d, analista))!.Estado);
        await using (var db = d.Admin())
            Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "acceso_reservado_suspendido" && b.EntidadId == analista.ToString()));

        // Volver a tener acceso exige que la persona cambie primero su clave temporal y despues una nueva confirmacion
        // (el camino real por /me/clave se prueba en ClaveTemporalPlanillaTests; aqui se simula el cambio).
        Assert.Equal(HttpStatusCode.Conflict, (await Confirmar(d.Cliente(custodio, inst), analista)).StatusCode);
        await using (var db = d.Admin())
        {
            var u = await db.Usuarios.SingleAsync(x => x.Id == analista);
            u.DebeCambiarClave = false;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista));
        Assert.Equal(HttpStatusCode.NoContent, (await Confirmar(d.Cliente(custodio, inst), analista)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await AccesoPlanilla(inst, analista));
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista, "calcular"));

        // Restablecer la clave de una persona custodia la retira: quien administra no puede entrar con su cuenta y confirmar.
        Assert.Equal(HttpStatusCode.OK, (await d.Cliente(admin, inst).PostAsync($"/usuarios/{custodio}/reset-clave", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Confirmar(d.Cliente(custodio, inst), analista, "calcular")).StatusCode);
    }

    private record EditarUsuario(string Nombre, bool Activo);

    private sealed class BitacoraNula : IBitacoraServicio
    {
        public Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior = null, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior, string? valorNuevo, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    [Fact]
    public async Task Desactivar_usuario_suspende_sus_accesos_y_retira_su_custodia_y_reactivar_no_restaura()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-desact");
        var admin = await d.Usuario(inst, "adm@cust-desact.test", admin: true);
        var analista = await d.UsuarioPlanilla(inst, "ana@cust-desact.test", "ver");
        var custodio = await d.Custodio(inst, "cus@cust-desact.test");
        var c = d.Cliente(admin, inst);
        Assert.Equal(HttpStatusCode.OK, await AccesoPlanilla(inst, analista));

        // Desactivar a quien tiene acceso confirmado: la fila queda Suspendida con motivo y bitacora.
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{analista}", new EditarUsuario("Ana", false))).StatusCode);
        var fila = (await Fila(d, analista))!;
        Assert.Equal(EstadoAccesoReservado.Suspendido, fila.Estado);
        Assert.Equal("Desactivaci\u00f3n del usuario", fila.MotivoSuspension);
        await using (var db = d.Admin())
            Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "acceso_reservado_suspendido" && b.EntidadId == analista.ToString()));

        // Desactivar a la persona custodia: su custodia queda retirada, con bitacora.
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{custodio}", new EditarUsuario("Cus", false))).StatusCode);
        await using (var db = d.Admin())
        {
            var custodia = await db.CustodiosAcceso.AsNoTracking().SingleAsync(x => x.InstitucionId == inst && x.UsuarioId == custodio);
            Assert.NotNull(custodia.RetiradoEn);
            Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "acceso_reservado_custodia_retirada" && b.EntidadId == custodio.ToString()));
        }

        // Reactivar no restaura nada: el acceso exige nueva confirmacion y la ex-custodia no puede confirmar.
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{analista}", new EditarUsuario("Ana", true))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{custodio}", new EditarUsuario("Cus", true))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista));
        Assert.Equal(HttpStatusCode.Forbidden, (await Confirmar(d.Cliente(custodio, inst), analista)).StatusCode);
        Assert.Equal(EstadoAccesoReservado.Suspendido, (await Fila(d, analista))!.Estado);
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var servicio = new CustodiaAccesos(db, new BitacoraNula());
            Assert.Equal(ResultadoConfirmacion.NoEsCustodio, await servicio.ConfirmarAsync(inst, custodio, analista, "planilla", "ver", true, default));
        }
    }

    [Fact]
    public async Task Custodio_con_rol_planilla_no_recibe_ese_acceso_ni_confirma()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-rolpl");
        var admin = await d.Usuario(inst, "adm@cust-rolpl.test", admin: true);
        var analista = await d.Usuario(inst, "ana@cust-rolpl.test", permisos: ("planilla", "ver"));
        var custodioA = await d.Custodio(inst, "cusa@cust-rolpl.test");
        var custodioB = await d.Custodio(inst, "cusb@cust-rolpl.test");
        var c = d.Cliente(admin, inst);

        // Despues de designada, la API ya no deja asignar a la custodia B un rol con planilla.ver (409, M2). Estado heredado
        // (de antes de ese bloqueo): se siembra la asignacion directo en la base y se verifica que igual no recibe ni confirma.
        var rolPlanilla = await CrearRolApi(c, "Planilla", false, "planilla.ver");
        Assert.Equal(HttpStatusCode.Conflict,
            (await c.PutAsJsonAsync($"/usuarios/{custodioB}/roles", new AsignarRoles([.. await RolesDe(d, custodioB), rolPlanilla]))).StatusCode);
        await using (var db = d.Admin())
        {
            db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = custodioB, RolId = rolPlanilla, InstitucionId = inst });
            await db.SaveChangesAsync();
        }

        // La otra custodia no la ve como "por confirmar" y confirmarla da 409 sin crear fila.
        var cA = d.Cliente(custodioA, inst);
        var lista = (await cA.GetFromJsonAsync<Lista>("/accesos-reservados/planilla"))!;
        Assert.DoesNotContain(lista.Pendientes, p => p.UsuarioId == custodioB);
        Assert.Contains(lista.Pendientes, p => p.UsuarioId == analista);
        var r = await Confirmar(cA, custodioB);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("custodia", await r.Content.ReadAsStringAsync());
        Assert.Null(await Fila(d, custodioB));
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, custodioB));

        // Y la custodia B, con ese rol, deja de ser apta: no puede confirmar a otros.
        Assert.Equal(HttpStatusCode.Forbidden, (await Confirmar(d.Cliente(custodioB, inst), analista)).StatusCode);
        Assert.Null(await Fila(d, analista));
    }

    private static async Task<string[]> PermisosDeRol(DatosTenant d, long rol)
    {
        await using var db = d.Admin();
        return await db.RolPermisos.Where(rp => rp.RolId == rol).Select(rp => rp.Permiso.Recurso + "." + rp.Permiso.Accion)
            .OrderBy(x => x).ToArrayAsync();
    }

    [Fact]
    public async Task Asignar_a_una_custodia_un_rol_con_planilla_da_409_y_un_rol_comun_si_se_asigna()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-m2-asig");
        var admin = await d.Usuario(inst, "adm@cust-m2-asig.test", admin: true);
        var custodio = await d.Custodio(inst, "cus@cust-m2-asig.test");
        var c = d.Cliente(admin, inst);
        var rolesAntes = await RolesDe(d, custodio);
        var rolPlanilla = await CrearRolApi(c, "Planilla", false, "planilla.ver");

        var r = await c.PutAsJsonAsync($"/usuarios/{custodio}/roles", new AsignarRoles([.. rolesAntes, rolPlanilla]));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("custodia de planilla", await r.Content.ReadAsStringAsync());
        Assert.Equal(rolesAntes.Order(), (await RolesDe(d, custodio)).Order());
        await using (var db = d.Admin())
            Assert.False(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "usuario_roles" && b.EntidadId == custodio.ToString()));

        // Un rol sin recursos reservados si se le asigna, y la custodia sigue apta.
        var rolComun = await CrearRolApi(c, "Consulta", false, "personas.ver");
        Assert.Equal(HttpStatusCode.NoContent,
            (await c.PutAsJsonAsync($"/usuarios/{custodio}/roles", new AsignarRoles([.. rolesAntes, rolComun]))).StatusCode);
        Assert.Contains(rolComun, await RolesDe(d, custodio));
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            Assert.Null(await new CustodiaAccesos(db, new BitacoraNula()).ValidarCandidatoAsync(inst, custodio, default));

        // Quien ya no es custodia (designacion retirada) si puede recibir el rol con planilla.
        await using (var db = d.Admin())
            await db.CustodiosAcceso.Where(x => x.UsuarioId == custodio)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RetiradoEn, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.NoContent,
            (await c.PutAsJsonAsync($"/usuarios/{custodio}/roles", new AsignarRoles([.. rolesAntes, rolPlanilla]))).StatusCode);
    }

    [Fact]
    public async Task Agregar_planilla_a_un_rol_que_tiene_una_custodia_da_409()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-m2-rol");
        var admin = await d.Usuario(inst, "adm@cust-m2-rol.test", admin: true);
        var custodio = await d.Custodio(inst, "cus@cust-m2-rol.test", ("personas", "ver"));
        var c = d.Cliente(admin, inst);
        var rol = (await RolesDe(d, custodio)).Single();

        // Activo o no (criterio estricto: un rol inactivo se puede reactivar).
        foreach (var activo in new[] { true, false })
        {
            var r = await c.PutAsJsonAsync($"/roles/{rol}", new Editar("Rol custodia", false, activo, ["personas.ver", "planilla.ver"]));
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Contains("custodia de planilla", await r.Content.ReadAsStringAsync());
        }
        Assert.Equal(new[] { "personas.ver" }, await PermisosDeRol(d, rol));

        // Agregar un permiso no reservado al mismo rol si se permite.
        Assert.Equal(HttpStatusCode.NoContent,
            (await c.PutAsJsonAsync($"/roles/{rol}", new Editar("Rol custodia", false, true, ["personas.ver", "personas.ver.todas"]))).StatusCode);
        Assert.Equal(new[] { "personas.ver", "personas.ver.todas" }, await PermisosDeRol(d, rol));

        // Un rol que no tiene custodias si recibe planilla (el acceso igual exige confirmacion).
        var analista = await d.Usuario(inst, "ana@cust-m2-rol.test", permisos: ("personas", "ver"));
        var rolAnalista = (await RolesDe(d, analista)).Single();
        Assert.Equal(HttpStatusCode.NoContent,
            (await c.PutAsJsonAsync($"/roles/{rolAnalista}", new Editar("Rol analista", false, true, ["personas.ver", "planilla.ver"]))).StatusCode);
    }

    /// <summary>Rol creado directo en la base (activo o no), para cubrir tambien roles inactivos que la API no deja asignar.</summary>
    private static async Task<long> RolDirecto(DatosTenant d, long inst, bool esAdmin, bool activo, params string[] permisos)
    {
        await using var db = d.Admin();
        var rol = new Rol { InstitucionId = inst, Nombre = "rd-" + Guid.NewGuid().ToString("N"), EsAdmin = esAdmin, Activo = activo };
        db.Roles.Add(rol);
        await db.SaveChangesAsync();
        foreach (var clave in permisos)
        {
            var p = await db.Permisos.SingleAsync(x => x.Recurso + "." + x.Accion == clave);
            db.RolPermisos.Add(new RolPermiso { RolId = rol.Id, PermisoId = p.Id, InstitucionId = inst });
        }
        await db.SaveChangesAsync();
        return rol.Id;
    }

    [Theory]
    [InlineData("admin", true)]
    [InlineData("roles.editar", true)]
    [InlineData("usuarios.editar", true)]
    [InlineData("admin", false)]
    [InlineData("usuarios.editar", false)]
    public async Task Asignar_a_una_custodia_un_rol_que_la_haria_inapta_da_409(string tipo, bool activo)
    {
        var d = new DatosTenant(pg);
        var cod = $"cust-apt-{tipo.Replace('.', '-')}-{(activo ? "a" : "i")}";
        var inst = await d.Institucion(cod);
        var admin = await d.Usuario(inst, $"adm@{cod}.test", admin: true);
        var custodio = await d.Custodio(inst, $"cus@{cod}.test");
        var c = d.Cliente(admin, inst);
        var rolesAntes = await RolesDe(d, custodio);
        var rol = tipo == "admin" ? await RolDirecto(d, inst, true, activo) : await RolDirecto(d, inst, false, activo, tipo);

        if (activo)
        {
            var r = await c.PutAsJsonAsync($"/usuarios/{custodio}/roles", new AsignarRoles([.. rolesAntes, rol]));
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            var texto = await r.Content.ReadAsStringAsync();
            Assert.Contains("custodia de planilla", texto);
            Assert.Contains("aptitud", texto);
            Assert.Equal(rolesAntes.Order(), (await RolesDe(d, custodio)).Order());
        }
        // Rol inactivo: la API lo rechaza antes (400, solo roles activos); el criterio del servicio igual lo cuenta.
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        Assert.NotNull(await new CustodiaAccesos(db, new BitacoraNula()).ConflictoRolesDeCustodiaAsync(inst, custodio, [rol], default));
    }

    [Fact]
    public async Task Quien_no_es_custodia_si_recibe_un_rol_de_administracion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-apt-noc");
        var admin = await d.Usuario(inst, "adm@cust-apt-noc.test", admin: true);
        var otra = await d.Usuario(inst, "otra@cust-apt-noc.test");
        await d.Custodio(inst, "cus@cust-apt-noc.test");

        var r = await d.Cliente(admin, inst).PutAsJsonAsync($"/usuarios/{otra}/roles", new AsignarRoles(await RolesDe(d, admin)));

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("roles.editar")]
    [InlineData("usuarios.editar")]
    public async Task Editar_el_rol_de_una_custodia_para_hacerla_inapta_da_409(string tipo)
    {
        var d = new DatosTenant(pg);
        var cod = $"cust-aptr-{tipo.Replace('.', '-')}";
        var inst = await d.Institucion(cod);
        var admin = await d.Usuario(inst, $"adm@{cod}.test", admin: true);
        var custodio = await d.Custodio(inst, $"cus@{cod}.test", ("personas", "ver"));
        var c = d.Cliente(admin, inst);
        var rol = (await RolesDe(d, custodio)).Single();
        string[] permisos = tipo == "admin" ? ["personas.ver"] : ["personas.ver", tipo];

        var r = await c.PutAsJsonAsync($"/roles/{rol}", new Editar("Rol custodia", tipo == "admin", true, permisos));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var texto = await r.Content.ReadAsStringAsync();
        Assert.Contains("custodia de planilla", texto);
        Assert.Contains("aptitud", texto);
        Assert.Equal(new[] { "personas.ver" }, await PermisosDeRol(d, rol));
        await using (var db = d.Admin())
            Assert.False((await db.Roles.AsNoTracking().SingleAsync(x => x.Id == rol)).EsAdmin);

        // Sin esos permisos, editar el rol de la custodia funciona y ella sigue apta.
        Assert.Equal(HttpStatusCode.NoContent,
            (await c.PutAsJsonAsync($"/roles/{rol}", new Editar("Rol custodia 2", false, true, ["personas.ver", "personas.ver.todas"]))).StatusCode);
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            Assert.Null(await new CustodiaAccesos(db, new BitacoraNula()).ValidarCandidatoAsync(inst, custodio, default));

        // Un rol sin custodias si puede pasar a administracion.
        var otro = await d.Usuario(inst, $"otro@{cod}.test");
        var rolOtro = (await RolesDe(d, otro)).Single();
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/roles/{rolOtro}", new Editar("Rol otro", true, true, []))).StatusCode);
    }

    [Fact]
    public async Task Custodia_vigente_con_rol_y_fila_confirmada_no_accede_y_al_retirarse_si()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-carrera");
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
        var otra = await d.Usuario(inst, "otra@cust-carrera.test");
        // Resultado de la carrera confirmacion/designacion, sembrado directo: custodia vigente de planilla, con un rol activo
        // que da planilla.ver y una fila Confirmado (confirmada por otra persona).
        var custodio = await d.Custodio(inst, "cus@cust-carrera.test", ("planilla", "ver"));
        await using (var db = d.Admin())
        {
            db.AccesosReservados.Add(new AccesoReservado
            {
                InstitucionId = inst, UsuarioId = custodio, Recurso = RecursosReservados.Planilla, Accion = "ver",
                Estado = EstadoAccesoReservado.Confirmado, ConfirmadoPor = otra, ConfirmadoEn = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var c = d.Cliente(custodio, inst);

        // Defensa en profundidad: quien custodia el recurso nunca accede, ni en el endpoint ni en /me/permisos (token/UI).
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/planillas/estado")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, custodio));
        Assert.DoesNotContain("planilla.ver", await MisPermisos(d, custodio, inst));

        // Retirada la custodia (p. ej. redesignacion, que no toca sus filas): la fila sigue Confirmado y el rol vigente,
        // asi que vuelve a tener acceso. Es correcto: la confirmacion la hizo otra custodia con step-up; H3 solo suspende al
        // ENTRAR como custodia, y el retiro por desactivacion o restablecimiento de clave ya suspende las filas (H1).
        await using (var db = d.Admin())
            await db.CustodiosAcceso.Where(x => x.UsuarioId == custodio)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RetiradoEn, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/planillas/estado")).StatusCode);
        Assert.Contains("planilla.ver", await MisPermisos(d, custodio, inst));

        // Solo mientras siga Confirmado: suspendida, no accede.
        await using (var db = d.Admin())
            await db.AccesosReservados.Where(a => a.UsuarioId == custodio)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Estado, EstadoAccesoReservado.Suspendido));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/planillas/estado")).StatusCode);
    }

    [Fact]
    public async Task Desactivar_al_ultimo_admin_da_409_y_no_toca_accesos_ni_custodia()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-ultadm");
        var admin = await d.Usuario(inst, "adm@cust-ultadm.test", admin: true);
        var otro = await d.Usuario(inst, "otro@cust-ultadm.test");
        // Estado sembrado directo (las reglas de aptitud no lo permitirian por la API): el unico admin tiene una fila
        // Confirmado y una custodia vigente; el 409 de ultimo administrador debe ocurrir ANTES de suspender nada.
        await using (var db = d.Admin())
        {
            db.AccesosReservados.Add(new AccesoReservado
            {
                InstitucionId = inst, UsuarioId = admin, Recurso = RecursosReservados.Planilla, Accion = "ver",
                Estado = EstadoAccesoReservado.Confirmado, ConfirmadoPor = otro, ConfirmadoEn = DateTimeOffset.UtcNow,
            });
            db.CustodiosAcceso.Add(new CustodioAcceso
            {
                InstitucionId = inst, UsuarioId = admin, Recurso = RecursosReservados.Planilla, DesignadoPor = 0, DesignadoEn = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var r = await d.Cliente(admin, inst).PutAsJsonAsync($"/usuarios/{admin}", new EditarUsuario("Adm", false));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var fila = (await Fila(d, admin))!;
        Assert.Equal((EstadoAccesoReservado.Confirmado, (string?)null), (fila.Estado, fila.MotivoSuspension));
        await using (var db = d.Admin())
        {
            Assert.Null((await db.CustodiosAcceso.AsNoTracking().SingleAsync(x => x.InstitucionId == inst && x.UsuarioId == admin)).RetiradoEn);
            Assert.True((await db.Usuarios.AsNoTracking().SingleAsync(u => u.Id == admin)).Activo);
            Assert.False(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.EntidadId == admin.ToString()
                && (b.Accion == "acceso_reservado_suspendido" || b.Accion == "acceso_reservado_custodia_retirada")));
        }
    }

    [Fact]
    public async Task Quitar_y_devolver_el_rol_exige_nueva_confirmacion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-quitar");
        var admin = await d.Usuario(inst, "adm@cust-quitar.test", admin: true);
        var analista = await d.UsuarioPlanilla(inst, "ana@cust-quitar.test", "ver");
        var c = d.Cliente(admin, inst);
        var rolAnalista = (await RolesDe(d, analista)).Single();
        Assert.Equal(HttpStatusCode.OK, await AccesoPlanilla(inst, analista));

        // Quitar el rol a la persona y devolverlo.
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{analista}/roles", new AsignarRoles([]))).StatusCode);
        Assert.Null(await Fila(d, analista));
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{analista}/roles", new AsignarRoles([rolAnalista]))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista));
        await using (var db = d.Admin())
            Assert.True(await db.Bitacora.AnyAsync(b => b.InstitucionId == inst && b.Accion == "acceso_reservado_revocado" && b.EntidadId == analista.ToString()));

        // Quitar el permiso del rol y devolverlo.
        var analista2 = await d.UsuarioPlanilla(inst, "ana2@cust-quitar.test", "ver");
        var rol2 = (await RolesDe(d, analista2)).Single();
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/roles/{rol2}", new Editar("r2", false, true, []))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/roles/{rol2}", new Editar("r2", false, true, ["planilla.ver"]))).StatusCode);
        Assert.Null(await Fila(d, analista2));
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista2));

        // Desactivar el rol (DELETE) tambien revoca.
        var analista3 = await d.UsuarioPlanilla(inst, "ana3@cust-quitar.test", "ver");
        var rol3 = (await RolesDe(d, analista3)).Single();
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/roles/{rol3}")).StatusCode);
        Assert.Null(await Fila(d, analista3));
    }

    [Fact]
    public async Task Crear_usuario_con_rol_reservado_no_da_acceso()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-crear");
        var admin = await d.Usuario(inst, "adm@cust-crear.test", admin: true);
        var custodio = await d.Custodio(inst, "cus@cust-crear.test");
        var c = d.Cliente(admin, inst);
        var rol = await CrearRolApi(c, "Analista planilla", false, "planilla.ver");

        var r = await c.PostAsJsonAsync("/usuarios", new CrearUsuario("nuevo@cust-crear.test", "Nuevo", [rol]));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var nuevo = (await r.Content.ReadFromJsonAsync<UsuarioCreado>())!.Id;

        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, nuevo));
        Assert.DoesNotContain("planilla.ver", await MisPermisos(d, nuevo, inst));
        var lista = (await d.Cliente(custodio, inst).GetFromJsonAsync<Lista>("/accesos-reservados/planilla"))!;
        Assert.Contains(lista.Pendientes, p => p.UsuarioId == nuevo && p.Accion == "ver" && p.Rol == "Analista planilla");
    }

    [Fact]
    public async Task Custodio_no_ve_accesos_de_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("cust-inst-a");
        var b = await d.Institucion("cust-inst-b");
        var custodioA = await d.Custodio(a, "cus@cust-inst-a.test");
        var ajeno = await d.Usuario(b, "ana@cust-inst-b.test", permisos: ("planilla", "ver"));
        var confirmadoB = await d.UsuarioPlanilla(b, "conf@cust-inst-b.test", "ver");
        var c = d.Cliente(custodioA, a);

        var lista = (await c.GetFromJsonAsync<Lista>("/accesos-reservados/planilla"))!;
        Assert.DoesNotContain(lista.Pendientes, p => p.UsuarioId == ajeno);
        Assert.Equal(HttpStatusCode.NotFound, (await Confirmar(c, ajeno)).StatusCode);
        Assert.Null(await Fila(d, ajeno));
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync("/accesos-reservados/planilla/revocar", new Revocacion(confirmadoB, null, "x"))).StatusCode);
        Assert.Equal(EstadoAccesoReservado.Confirmado, (await Fila(d, confirmadoB))!.Estado);

        // Con la cabecera de otra institucion no es custodio de nada.
        var cruzado = d.Cliente(custodioA, b);
        Assert.Equal(HttpStatusCode.Forbidden, (await cruzado.GetAsync("/accesos-reservados/planilla")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Confirmar(cruzado, ajeno)).StatusCode);
        Assert.Null(await Fila(d, ajeno));
    }

    [Fact]
    public async Task Custodio_revoca_un_acceso_confirmado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cust-revoca");
        var analista = await d.UsuarioPlanilla(inst, "ana@cust-revoca.test", "ver");
        var custodio = await d.Custodio(inst, "cus@cust-revoca.test");

        var r = await d.Cliente(custodio, inst).PostAsJsonAsync("/accesos-reservados/planilla/revocar", new Revocacion(analista, "ver", "Cambio de funciones"));

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(EstadoAccesoReservado.Suspendido, (await Fila(d, analista))!.Estado);
        Assert.Equal(HttpStatusCode.Forbidden, await AccesoPlanilla(inst, analista));
        Assert.Equal(HttpStatusCode.Forbidden, (await d.Cliente(analista, inst).PostAsJsonAsync("/accesos-reservados/planilla/revocar", new Revocacion(analista, "ver", "x"))).StatusCode);
    }
}
