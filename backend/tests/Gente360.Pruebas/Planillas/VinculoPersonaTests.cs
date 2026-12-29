using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 33.2 Task 1 (R11): el vinculo usuario-persona lo confirma una custodia antes de usar Mi planilla. Cambiar o quitar
/// la persona, restablecer la clave o reactivar la cuenta (por cualquier via) deja el vinculo sin confirmar; cambiar o quitar
/// la persona suspende ademas los accesos de planilla del usuario (falla cerrada). Sin persona se conserva el 409 de main.
/// </summary>
public class VinculoPersonaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string MigracionPrevia = "20261228051708_Inc271CadenaPlazo";
    private const string Mi = "/planillas/mi-planilla/";
    private const string MensajeNoConfirmado = "Su usuario a\u00fan no est\u00e1 confirmado para planilla; consulte a Recursos Humanos.";

    private record Pendiente(long UsuarioId, string Nombre, string Correo, long PersonaId, string Persona, bool ClaveTemporal);

    private static async Task ActivarModulo(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string ced)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = ced, Nombre = "Ana", PrimerApellido = "Mora",
            Estado = EstadoPersona.Activo, FechaIngreso = new(2015, 1, 1), FechaBaseAntiguedad = new(2015, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Liga directo en BD (SQL crudo) y, opcional, deja el vinculo confirmado como lo dejaria la migracion.</summary>
    private static async Task Ligar(DatosTenant d, long usuario, long? persona, bool confirmado)
    {
        await using var db = d.Admin();
        await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_id = {0} WHERE id = {1}", persona!, usuario);
        if (confirmado)
            await db.Database.ExecuteSqlRawAsync("UPDATE usuario SET persona_confirmada_id = persona_id WHERE id = {0}", usuario);
    }

    private static async Task Sql(DatosTenant d, string sql, long usuario)
    {
        await using var db = d.Admin();
        await db.Database.ExecuteSqlRawAsync(sql, usuario);
    }

    private static async Task<long?> Confirmada(DatosTenant d, long usuario)
    {
        await using var db = d.Admin();
        return await db.Database.SqlQueryRaw<long?>("SELECT persona_confirmada_id AS \"Value\" FROM usuario WHERE id = {0}", usuario).SingleAsync();
    }

    private static Task<HttpResponseMessage> MiPlanilla(DatosTenant d, long usuario, long inst) =>
        d.Cliente(usuario, inst).GetAsync(Mi);

    private static Task<HttpResponseMessage> Confirmar(DatosTenant d, long custodio, long inst, long usuario, bool verificado = true,
        string recurso = "planilla") =>
        d.Cliente(custodio, inst).PostAprobarJsonAsync($"/accesos-reservados/{recurso}/vinculos/{usuario}/confirmar", new { verificado });

    private static async Task<List<Pendiente>> Vinculos(DatosTenant d, long custodio, long inst)
    {
        var r = await d.Cliente(custodio, inst).GetAsync("/accesos-reservados/planilla/vinculos");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<List<Pendiente>>())!;
    }

    /// <summary>403 { error = "vinculo_no_confirmado", mensaje } con el mensaje exacto.</summary>
    private static async Task NoConfirmado(HttpResponseMessage r)
    {
        var cuerpo = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.Forbidden, $"{(int)r.StatusCode} {cuerpo}");
        using var doc = JsonDocument.Parse(cuerpo);
        Assert.Equal("vinculo_no_confirmado", doc.RootElement.GetProperty("error").GetString());
        Assert.Equal(MensajeNoConfirmado, doc.RootElement.GetProperty("mensaje").GetString());
    }

    private static async Task Abierta(HttpResponseMessage r)
    {
        var cuerpo = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {cuerpo}");
    }

    // ---------------------------------------------------------------- migracion (Review Focus 4)

    private sealed record ResultadoMigracion(long PersonaLigada, Dictionary<string, long?> Filas);

    /// <summary>
    /// Contenedor propio, compartido por las dos pruebas de la migracion: se migra hasta ANTES de Inc332VinculoPersona, se
    /// siembran usuarios (ligado, suelto y ligado con clave temporal) y se aplica la migracion.
    /// </summary>
    private static readonly Lazy<Task<ResultadoMigracion>> Migracion = new(MigrarAsync);

    private static async Task<ResultadoMigracion> MigrarAsync()
    {
        await using var contenedor = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await contenedor.StartAsync();
        var opciones = new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(contenedor.GetConnectionString()).Options;
        await using var db = new Gente360DbContext(opciones);
        var migrador = db.GetService<IMigrator>();
        await migrador.MigrateAsync(MigracionPrevia);

        var inst = new Institucion { Codigo = "vin-mig", Nombre = "x", Tipo = TipoInstitucion.Publico, PaqueteNormativo = "x" };
        db.Instituciones.Add(inst);
        await db.SaveChangesAsync();
        var personas = new List<long>();
        foreach (var ced in new[] { "1", "2" })
        {
            var p = new Persona
            {
                InstitucionId = inst.Id, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = ced, Nombre = "N", PrimerApellido = "A" + ced,
                Estado = EstadoPersona.Activo, FechaIngreso = new(2020, 1, 1), FechaBaseAntiguedad = new(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            personas.Add(p.Id);
        }
        foreach (var (correo, persona, temporal) in new[]
                 { ("ligado@x.test", personas[0].ToString(), "false"), ("suelto@x.test", "NULL", "false"), ("temporal@x.test", personas[1].ToString(), "true") })
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO usuario (institucion_id, correo, nombre, contrasena_hash, activo, persona_id, debe_cambiar_clave) " +
                $"VALUES ({inst.Id}, '{correo}', '{correo}', 'x', true, {persona}, {temporal})");

        await migrador.MigrateAsync();

        await using var cn = new NpgsqlConnection(contenedor.GetConnectionString());
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT correo, persona_confirmada_id FROM usuario ORDER BY correo", cn);
        await using var r = await cmd.ExecuteReaderAsync();
        var filas = new Dictionary<string, long?>();
        while (await r.ReadAsync()) filas[r.GetString(0)] = r.IsDBNull(1) ? null : r.GetInt64(1);
        return new ResultadoMigracion(personas[0], filas);
    }

    [Fact]
    public async Task Vinculo_existente_queda_confirmado_por_la_migracion()
    {
        var m = await Migracion.Value;

        Assert.Equal(m.PersonaLigada, m.Filas["ligado@x.test"]);
        Assert.Null(m.Filas["suelto@x.test"]);
    }

    [Fact]
    public async Task Vinculo_con_clave_temporal_no_se_confirma_en_la_migracion()
    {
        var m = await Migracion.Value;

        // Con clave temporal, quien administra la conoce: el vinculo no se da por confirmado.
        Assert.Null(m.Filas["temporal@x.test"]);
    }

    // ---------------------------------------------------------------- flujo de confirmacion

    [Fact]
    public async Task Religar_usuario_bloquea_mi_planilla_hasta_que_custodia_confirme()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-relig");
        await ActivarModulo(d, inst);
        var admin = await d.Usuario(inst, "adm@vin-relig.test", admin: true);
        var custodio = await d.Custodio(inst, "cus@vin-relig.test");
        var p1 = await Persona(d, inst, "vin-relig-1");
        var p2 = await Persona(d, inst, "vin-relig-2");
        var u = await d.Usuario(inst, "fun@vin-relig.test");
        await Ligar(d, u, p1, confirmado: true);
        await Abierta(await MiPlanilla(d, u, inst));

        Assert.Equal(HttpStatusCode.NoContent,
            (await d.Cliente(admin, inst).PutAsJsonAsync($"/usuarios/{u}/persona", new { personaId = p2 })).StatusCode);
        await NoConfirmado(await MiPlanilla(d, u, inst));
        Assert.Null(await Confirmada(d, u));

        var pendiente = Assert.Single(await Vinculos(d, custodio, inst), x => x.UsuarioId == u);
        Assert.Equal(p2, pendiente.PersonaId);
        Assert.False(pendiente.ClaveTemporal);

        Assert.Equal(HttpStatusCode.NoContent, (await Confirmar(d, custodio, inst, u)).StatusCode);
        await Abierta(await MiPlanilla(d, u, inst));
        Assert.Equal(p2, await Confirmada(d, u));
        Assert.DoesNotContain(await Vinculos(d, custodio, inst), x => x.UsuarioId == u);
        await using (var db = d.Admin())
        {
            var b = await db.Bitacora.AsNoTracking().SingleAsync(b => b.InstitucionId == inst && b.Accion == "usuario_persona_vinculo_confirmado");
            Assert.Equal("usuario", b.Entidad);
            Assert.Equal(u.ToString(), b.EntidadId);
        }

        // Volver a la persona confirmada antes no revive esa confirmacion.
        Assert.Equal(HttpStatusCode.NoContent,
            (await d.Cliente(admin, inst).PutAsJsonAsync($"/usuarios/{u}/persona", new { personaId = p1 })).StatusCode);
        await NoConfirmado(await MiPlanilla(d, u, inst));
    }

    [Fact]
    public async Task Restablecer_clave_por_admin_anula_la_confirmacion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-reset");
        await ActivarModulo(d, inst);
        var admin = await d.Usuario(inst, "adm@vin-reset.test", admin: true);
        var p = await Persona(d, inst, "vin-reset-1");
        var u = await d.UsuarioPlanilla(inst, "fun@vin-reset.test", "ver");
        await Ligar(d, u, p, confirmado: true);
        await Abierta(await MiPlanilla(d, u, inst));

        Assert.Equal(HttpStatusCode.OK, (await d.Cliente(admin, inst).PostAsync($"/usuarios/{u}/reset-clave", null)).StatusCode);

        Assert.Null(await Confirmada(d, u));
        // Aun cuando la persona (o quien conocia la temporal) deja de tener clave temporal, el vinculo sigue sin confirmar.
        await Sql(d, "UPDATE usuario SET debe_cambiar_clave = false WHERE id = {0}", u);
        await NoConfirmado(await MiPlanilla(d, u, inst));
        await using var db = d.Admin();
        Assert.Equal(EstadoAccesoReservado.Suspendido,
            (await db.AccesosReservados.AsNoTracking().SingleAsync(a => a.UsuarioId == u && a.Accion == "ver")).Estado);
    }

    [Fact]
    public async Task Reactivar_anula_la_confirmacion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-react");
        await ActivarModulo(d, inst);
        var admin = await d.Usuario(inst, "adm@vin-react.test", admin: true);
        var p = await Persona(d, inst, "vin-react-1");
        var u = await d.Usuario(inst, "fun@vin-react.test");
        await Ligar(d, u, p, confirmado: true);
        var c = d.Cliente(admin, inst);

        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{u}", new { nombre = "Fun", activo = false })).StatusCode);
        // Aun si el vinculo hubiera quedado confirmado mientras estaba inactivo (escritura directa), reactivar lo anula.
        await Ligar(d, u, p, confirmado: true);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"/usuarios/{u}", new { nombre = "Fun", activo = true })).StatusCode);

        Assert.Null(await Confirmada(d, u));
        await NoConfirmado(await MiPlanilla(d, u, inst));
    }

    [Fact]
    public async Task Cambiar_la_propia_clave_no_anula()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-propia-clave");
        await ActivarModulo(d, inst);
        var p = await Persona(d, inst, "vin-propia-clave-1");
        var u = await d.Usuario(inst, "fun@vin-propia-clave.test");
        await Ligar(d, u, p, confirmado: true);

        // Camino real de la titular: ingresa (JWT) y cambia su clave en POST /me/clave.
        using (var fabrica = new FabricaApiJwt(pg.CadenaApp))
        {
            var c = fabrica.CreateClient();
            var login = await c.PostAsJsonAsync("/auth/login",
                new { correo = "fun@vin-propia-clave.test", contrasena = StepUpHttp.Clave, codigoInstitucion = "vin-propia-clave" });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            using var doc = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", doc.RootElement.GetProperty("token").GetString());
            var r = await c.PostAsJsonAsync("/me/clave", new { claveActual = StepUpHttp.Clave, claveNueva = "Otra-Clave-Nueva-456" });
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }

        Assert.Equal(p, await Confirmada(d, u));
        await Abierta(await MiPlanilla(d, u, inst));
    }

    // ---------------------------------------------------------------- base de datos (Review Focus 1)

    [Fact]
    public async Task Trigger_anula_la_confirmacion_por_sql_directo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-bd");
        await ActivarModulo(d, inst);
        var p1 = await Persona(d, inst, "vin-bd-1");
        var p2 = await Persona(d, inst, "vin-bd-2");
        var u = await d.Usuario(inst, "fun@vin-bd.test");

        // 1) Cambio de persona por escritura directa.
        await Ligar(d, u, p1, confirmado: true);
        Assert.Equal(p1, await Confirmada(d, u));
        await Sql(d, $"UPDATE usuario SET persona_id = {p2} WHERE id = {{0}}", u);
        Assert.Null(await Confirmada(d, u));
        await NoConfirmado(await MiPlanilla(d, u, inst));

        // 2) Clave temporal por escritura directa.
        await Ligar(d, u, p2, confirmado: true);
        await Sql(d, "UPDATE usuario SET debe_cambiar_clave = true WHERE id = {0}", u);
        Assert.Null(await Confirmada(d, u));

        // 3) Reactivacion por escritura directa (desactivar no anula; reactivar si).
        await Sql(d, "UPDATE usuario SET debe_cambiar_clave = false, activo = false WHERE id = {0}", u);
        await Ligar(d, u, p2, confirmado: true);
        Assert.Equal(p2, await Confirmada(d, u));
        await Sql(d, "UPDATE usuario SET activo = true WHERE id = {0}", u);
        Assert.Null(await Confirmada(d, u));

        // CHECK: una confirmacion nunca apunta a otra persona que la ligada.
        await using var db = d.Admin();
        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync($"UPDATE usuario SET persona_confirmada_id = {p1} WHERE id = {{0}}", u));
        Assert.Equal("ck_usuario_persona_confirmada", ex.ConstraintName);
    }

    [Fact]
    public async Task Usuario_nuevo_nace_sin_confirmar()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-ins");
        var p = await Persona(d, inst, "vin-ins-1");
        var p2 = await Persona(d, inst, "vin-ins-2");
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO usuario (institucion_id, correo, nombre, contrasena_hash, activo, persona_id, persona_confirmada_id) " +
                "VALUES ({0}, 'ins@vin-ins.test', 'x', 'x', true, {1}, {1})", inst, p);
        long u;
        await using (var db = d.Admin())
            u = await db.Usuarios.AsNoTracking().Where(x => x.Correo == "ins@vin-ins.test").Select(x => x.Id).SingleAsync();
        // Tambien por EF (la via de la aplicacion y del sembrador).
        var porEf = await d.UsuarioPoblacion(inst, "ef@vin-ins.test", p2);

        Assert.Null(await Confirmada(d, u));
        Assert.Null(await Confirmada(d, porEf));
    }

    [Fact]
    public async Task Religar_y_desligar_suspenden_los_accesos_planilla()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-susp");
        await ActivarModulo(d, inst);
        var admin = await d.Usuario(inst, "adm@vin-susp.test", admin: true);
        var p1 = await Persona(d, inst, "vin-susp-1");
        var p2 = await Persona(d, inst, "vin-susp-2");
        var p3 = await Persona(d, inst, "vin-susp-3");
        var religado = await d.UsuarioPlanilla(inst, "ana@vin-susp.test", "ver");
        var desligado = await d.UsuarioPlanilla(inst, "beto@vin-susp.test", "ver");
        await Ligar(d, religado, p1, confirmado: true);
        await Ligar(d, desligado, p3, confirmado: true);
        foreach (var u in new[] { religado, desligado })
            Assert.Equal(HttpStatusCode.OK, (await d.Cliente(u, inst).GetAsync("/planillas/estado")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await d.Cliente(admin, inst).PutAsJsonAsync($"/usuarios/{religado}/persona", new { personaId = p2 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await d.Cliente(admin, inst).PutAsJsonAsync($"/usuarios/{desligado}/persona", new { personaId = (long?)null })).StatusCode);

        foreach (var u in new[] { religado, desligado })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await d.Cliente(u, inst).GetAsync("/planillas/estado")).StatusCode);
            Assert.Null(await Confirmada(d, u));
            await using var db = d.Admin();
            var fila = await db.AccesosReservados.AsNoTracking().SingleAsync(a => a.UsuarioId == u && a.Accion == "ver");
            Assert.Equal(EstadoAccesoReservado.Suspendido, fila.Estado);
            Assert.Equal("vinculo_persona_cambiado", fila.MotivoSuspension);
        }
    }

    /// <summary>Custodia cuya suspension falla: sirve para probar que religar falla cerrado.</summary>
    public class CustodiaQueFalla : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? metodo, object?[]? args) =>
            throw new InvalidOperationException("suspension no disponible");
    }

    [Fact]
    public async Task Religar_falla_cerrado_si_no_se_pueden_suspender_los_accesos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-cerrado");
        await ActivarModulo(d, inst);
        var admin = await d.Usuario(inst, "adm@vin-cerrado.test", admin: true);
        var p1 = await Persona(d, inst, "vin-cerrado-1");
        var p2 = await Persona(d, inst, "vin-cerrado-2");
        var u = await d.UsuarioPlanilla(inst, "ana@vin-cerrado.test", "ver");
        await Ligar(d, u, p1, confirmado: true);

        var fabrica = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddScoped(_ => System.Reflection.DispatchProxy.Create<ICustodiaAccesos, CustodiaQueFalla>())));
        var c = fabrica.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", admin.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        try
        {
            var r = await c.PutAsJsonAsync($"/usuarios/{u}/persona", new { personaId = p2 });
            Assert.False(r.IsSuccessStatusCode);
        }
        catch (InvalidOperationException)
        {
            // el TestServer puede propagar la excepcion: igual cuenta como falla
        }

        // el vinculo no cambio: sigue la persona y la confirmacion de antes
        await using var db = d.Admin();
        Assert.Equal(p1, await db.Database.SqlQueryRaw<long?>("SELECT persona_id AS \"Value\" FROM usuario WHERE id = {0}", u).SingleAsync());
        Assert.Equal(p1, await Confirmada(d, u));
        Assert.False(await db.Bitacora.AnyAsync(x => x.InstitucionId == inst && x.Accion == "usuario_persona_asignada"));
    }

    [Fact]
    public async Task Custodia_no_confirma_su_propio_vinculo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-propio");
        await ActivarModulo(d, inst);
        var custodio = await d.Custodio(inst, "cus@vin-propio.test");
        var p = await Persona(d, inst, "vin-propio-1");
        await Ligar(d, custodio, p, confirmado: false);

        Assert.Equal(HttpStatusCode.Forbidden, (await Confirmar(d, custodio, inst, custodio)).StatusCode);

        Assert.Null(await Confirmada(d, custodio));
    }

    [Fact]
    public async Task Confirmar_sin_reautenticacion_no_aplica()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-stepup");
        await ActivarModulo(d, inst);
        var custodio = await d.Custodio(inst, "cus@vin-stepup.test");
        var p = await Persona(d, inst, "vin-stepup-1");
        var u = await d.Usuario(inst, "fun@vin-stepup.test");
        await Ligar(d, u, p, confirmado: false);
        var url = $"/accesos-reservados/planilla/vinculos/{u}/confirmar";

        var sinCabeceras = await d.Cliente(custodio, inst).PostAsJsonAsync(url, new { verificado = true });
        var claveMala = await d.Cliente(custodio, inst).PostAprobarJsonAsync(url, new { verificado = true }, "Clave-Incorrecta-1");
        var sinVerificar = await Confirmar(d, custodio, inst, u, verificado: false);

        Assert.Equal(HttpStatusCode.BadRequest, sinCabeceras.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, claveMala.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, sinVerificar.StatusCode);
        Assert.Null(await Confirmada(d, u));
    }

    [Fact]
    public async Task Usuario_con_clave_temporal_no_se_confirma()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-tmp");
        await ActivarModulo(d, inst);
        var custodio = await d.Custodio(inst, "cus@vin-tmp.test");
        var p = await Persona(d, inst, "vin-tmp-1");
        var u = await d.Usuario(inst, "fun@vin-tmp.test");
        await Ligar(d, u, p, confirmado: false);
        await Sql(d, "UPDATE usuario SET debe_cambiar_clave = true WHERE id = {0}", u);

        Assert.True(Assert.Single(await Vinculos(d, custodio, inst), x => x.UsuarioId == u).ClaveTemporal);
        Assert.Equal(HttpStatusCode.Conflict, (await Confirmar(d, custodio, inst, u)).StatusCode);
        Assert.Null(await Confirmada(d, u));
    }

    [Fact]
    public async Task Sin_persona_conserva_el_409_de_main()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("vin-sinp");
        await ActivarModulo(d, inst);
        var admin = await d.Usuario(inst, "adm@vin-sinp.test", admin: true);
        var suelto = await d.Usuario(inst, "suelto@vin-sinp.test");
        var p = await Persona(d, inst, "vin-sinp-1");
        var desligado = await d.Usuario(inst, "desl@vin-sinp.test");
        await Ligar(d, desligado, p, confirmado: true);
        Assert.Equal(HttpStatusCode.NoContent,
            (await d.Cliente(admin, inst).PutAsJsonAsync($"/usuarios/{desligado}/persona", new { personaId = (long?)null })).StatusCode);

        foreach (var u in new[] { suelto, desligado })
        {
            var r = await MiPlanilla(d, u, inst);
            var cuerpo = await r.Content.ReadAsStringAsync();
            Assert.True(r.StatusCode == HttpStatusCode.Conflict, $"{(int)r.StatusCode} {cuerpo}");
            using var doc = JsonDocument.Parse(cuerpo);
            Assert.Equal("Su usuario no est\u00e1 ligado a un funcionario.", doc.RootElement.GetProperty("mensaje").GetString());
        }
        Assert.Null(await Confirmada(d, desligado));
    }

    [Fact]
    public async Task Custodia_no_ve_vinculos_de_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var instA = await d.Institucion("vin-otraA");
        var instB = await d.Institucion("vin-otraB");
        await ActivarModulo(d, instA);
        await ActivarModulo(d, instB);
        var custodioA = await d.Custodio(instA, "cus@vin-otraA.test");
        var pB = await Persona(d, instB, "vin-otraB-1");
        var uB = await d.Usuario(instB, "fun@vin-otraB.test");
        await Ligar(d, uB, pB, confirmado: false);

        Assert.DoesNotContain(await Vinculos(d, custodioA, instA), x => x.UsuarioId == uB);
        Assert.Equal(HttpStatusCode.NotFound, (await Confirmar(d, custodioA, instA, uB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Confirmar(d, custodioA, instA, uB, recurso: "otro")).StatusCode);
        Assert.Null(await Confirmada(d, uB));
        // Quien no es custodia no ve la lista.
        var cualquiera = await d.Usuario(instA, "x@vin-otraA.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await d.Cliente(cualquiera, instA).GetAsync("/accesos-reservados/planilla/vinculos")).StatusCode);
    }
}
