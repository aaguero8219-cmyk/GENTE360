using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Seguridad;
using Gente360.Infraestructura.Semilla;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Inc 28: alta de cuentas de PLATAFORMA (usuario con institucion_id null y rol admin_plataforma). Existen para la doble
/// aprobacion de los parametros nacionales (quien propone no aprueba), asi que hacen falta al menos DOS. Solo la
/// plataforma las crea, con step-up, y la clave temporal va SOLO al correo de la cuenta nueva: nunca vuelve a quien la
/// crea (si volviera, una persona controlaria las dos cuentas). La BD es compartida: cada prueba usa correos propios.
/// </summary>
public class PlataformaUsuariosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Crear(string Correo, string Nombre);

    /// <summary>Envio de correo de prueba: captura lo enviado; puede simular canal sin configurar o fallo de SMTP.</summary>
    private sealed class EnvioFalso : IEnvioClaveTemporal
    {
        public bool Configurado { get; init; } = true;
        public bool Falla { get; init; }
        public List<(string Correo, string Nombre, string Clave)> Enviados { get; } = [];
        public List<(IReadOnlyList<string> Destinatarios, string CorreoNuevo)> Avisos { get; } = [];

        public Task EnviarAsync(string correo, string nombre, string clave, CancellationToken ct)
        {
            if (Falla) throw new IOException("SMTP caido (simulado)");
            Enviados.Add((correo, nombre, clave));
            return Task.CompletedTask;
        }

        public Task AvisarAltaAsync(IReadOnlyList<string> destinatarios, string correoNuevo, string nombreNuevo, CancellationToken ct)
        {
            Avisos.Add((destinatarios, correoNuevo));
            return Task.CompletedTask;
        }
    }

    private HttpClient Cliente(long actor, EnvioFalso? envio = null, bool conRol = true)
    {
        envio ??= new EnvioFalso();
        var c = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IEnvioClaveTemporal>();
            s.AddSingleton<IEnvioClaveTemporal>(envio);
        })).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", actor.ToString());
        if (conRol) c.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        return c;
    }

    private static Task<HttpResponseMessage> PostCrear(HttpClient c, Crear cuerpo, string? clave = StepUpHttp.Clave)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/plataforma/usuarios") { Content = JsonContent.Create(cuerpo) };
        if (clave is not null)
        {
            req.Headers.Add("X-StepUp-Metodo", "clave");
            req.Headers.Add("X-StepUp-Codigo", clave);
        }
        return c.SendAsync(req);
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

    /// <summary>Cuenta de plataforma que crea (existe en la BD con clave conocida: el step-up la verifica).</summary>
    private async Task<long> ActorPlataforma() => (await ActorPlataformaConCorreo()).Id;

    private async Task<(long Id, string Correo)> ActorPlataformaConCorreo()
    {
        await AsegurarRolPlataforma();
        await using var db = new DatosTenant(pg).Admin();
        var u = new Usuario
        {
            InstitucionId = null, Correo = Correo("actor"), Nombre = "Actor plataforma",
            ContrasenaHash = HashContrasena.Hash(StepUpHttp.Clave), Activo = true,
        };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        return (u.Id, u.Correo);
    }

    private async Task<bool> ExisteCuenta(string correo)
    {
        await using var db = new DatosTenant(pg).Admin();
        return await db.Usuarios.AnyAsync(u => u.InstitucionId == null && u.Correo == correo);
    }

    [Fact]
    public async Task Crea_la_cuenta_y_envia_la_clave_solo_al_correo_de_la_cuenta_nueva()
    {
        var rolId = await AsegurarRolPlataforma();
        var actor = await ActorPlataforma();
        var envio = new EnvioFalso();
        var correo = Correo("segunda");

        var r = await PostCrear(Cliente(actor, envio), new Crear(correo, "Segunda plataforma"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        var id = json.GetProperty("id").GetInt64();
        // La respuesta a quien crea NO trae la clave.
        Assert.False(json.TryGetProperty("claveTemporal", out _));
        Assert.Equal(["id"], json.EnumerateObject().Select(p => p.Name));

        // La clave fue SOLO al correo de la cuenta nueva y es la que quedo guardada (hash).
        var (enviadoA, nombre, clave) = Assert.Single(envio.Enviados);
        Assert.Equal(correo, enviadoA);
        Assert.Equal("Segunda plataforma", nombre);

        await using var db = new DatosTenant(pg).Admin();
        var u = await db.Usuarios.AsNoTracking().Include(x => x.Roles).SingleAsync(x => x.Id == id);
        Assert.Null(u.InstitucionId);           // cuenta de plataforma
        Assert.Equal(correo, u.Correo);
        Assert.True(HashContrasena.Verificar(clave, u.ContrasenaHash));
        Assert.True(u.DebeCambiarClave);        // obliga a cambiar la clave temporal
        Assert.True(u.Activo);
        Assert.Equal(rolId, u.Roles.Single().RolId);
        Assert.Null(u.Roles.Single().InstitucionId);

        // Bitacora tras el commit, con el actor y sin la clave.
        var b = await db.Bitacora.AsNoTracking().SingleAsync(x => x.Accion == "usuario_plataforma_creado" && x.EntidadId == id.ToString());
        Assert.Null(b.InstitucionId);
        Assert.Equal(actor, b.UsuarioId);
        Assert.DoesNotContain(clave, (b.ValorAnterior ?? "") + (b.ValorNuevo ?? ""));
        Assert.Contains(correo, b.ValorNuevo);  // el correo destino queda auditado
    }

    [Fact]
    public async Task Avisa_sin_clave_a_las_demas_cuentas_de_plataforma_activas()
    {
        var (actor, correoActor) = await ActorPlataformaConCorreo();
        var envio = new EnvioFalso();
        var correo = Correo("avisada");

        Assert.Equal(HttpStatusCode.Created, (await PostCrear(Cliente(actor, envio), new Crear(correo, "Nueva"))).StatusCode);

        var (destinatarios, correoNuevo) = Assert.Single(envio.Avisos);
        Assert.Equal(correo, correoNuevo);
        Assert.Contains(correoActor, destinatarios);       // las demas cuentas (incluida quien crea)
        Assert.DoesNotContain(correo, destinatarios);      // la cuenta nueva no se avisa a si misma
    }

    [Fact]
    public async Task Sin_step_up_o_con_clave_incorrecta_no_crea_la_cuenta()
    {
        var actor = await ActorPlataforma();
        var envio = new EnvioFalso();

        var sinStepUp = Correo("sin-stepup");
        Assert.Equal(HttpStatusCode.BadRequest, (await PostCrear(Cliente(actor, envio), new Crear(sinStepUp, "X"), clave: null)).StatusCode);
        Assert.False(await ExisteCuenta(sinStepUp));

        var claveMala = Correo("clave-mala");
        Assert.Equal(HttpStatusCode.BadRequest, (await PostCrear(Cliente(actor, envio), new Crear(claveMala, "X"), clave: "no-es-la-clave")).StatusCode);
        Assert.False(await ExisteCuenta(claveMala));

        Assert.Empty(envio.Enviados);
    }

    [Fact]
    public async Task Sin_canal_de_correo_responde_503_y_no_crea_la_cuenta()
    {
        var actor = await ActorPlataforma();
        var correo = Correo("sin-correo");

        var r = await PostCrear(Cliente(actor, new EnvioFalso { Configurado = false }), new Crear(correo, "X"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.False(await ExisteCuenta(correo));
    }

    [Fact]
    public async Task Si_el_correo_falla_responde_502_y_la_cuenta_no_queda_creada()
    {
        var actor = await ActorPlataforma();
        var correo = Correo("smtp-caido");

        var r = await PostCrear(Cliente(actor, new EnvioFalso { Falla = true }), new Crear(correo, "X"));
        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        Assert.False(await ExisteCuenta(correo));   // la transaccion se revirtio

        await using var db = new DatosTenant(pg).Admin();
        Assert.False(await db.Bitacora.AnyAsync(x => x.Accion == "usuario_plataforma_creado" && x.UsuarioId == actor));
    }

    [Fact]
    public async Task Correo_duplicado_responde_409_ignorando_mayusculas()
    {
        var actor = await ActorPlataforma();
        var correo = Correo("dup");

        Assert.Equal(HttpStatusCode.Created, (await PostCrear(Cliente(actor), new Crear(correo, "Uno"))).StatusCode);
        // El correo se normaliza a minusculas: el mismo en mayusculas tambien choca (indice unico NULLS NOT DISTINCT).
        var r = await PostCrear(Cliente(actor), new Crear(correo.ToUpperInvariant(), "Dos"));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Theory]
    [InlineData("", "Nombre")]              // correo vacio
    [InlineData("no-es-correo", "Nombre")]  // correo invalido
    [InlineData("valido@plataforma.test", "")] // nombre vacio
    [InlineData("valido@plataforma.test", "   ")] // nombre en blanco
    public async Task Rechaza_datos_invalidos_con_400(string correo, string nombre)
    {
        var actor = await ActorPlataforma();
        var envio = new EnvioFalso();
        var r = await PostCrear(Cliente(actor, envio), new Crear(correo, nombre));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Empty(envio.Enviados);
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
        Assert.Equal(HttpStatusCode.Forbidden, (await PostCrear(c, new Crear(Correo("x"), "X"))).StatusCode);

        // Plataforma autenticada pero SIN el rol admin_plataforma tampoco.
        var actor = await ActorPlataforma();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await PostCrear(Cliente(actor, conRol: false), new Crear(Correo("y"), "Y"))).StatusCode);
    }

    [Fact]
    public async Task La_cuenta_creada_habilita_la_doble_aprobacion_de_un_parametro_nacional()
    {
        var actor = await ActorPlataforma();

        // La segunda cuenta de plataforma, creada por el endpoint.
        var r = await PostCrear(Cliente(actor), new Crear(Correo("aprobador"), "Aprobador"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creada = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var codigo = "PLATDOS_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var monto = new { codigo, tipo = "Monto", valor = new { monto = "100.00" }, vigenteDesde = "2027-01-01", norma = "Decreto de prueba" };

        // Propone la cuenta 1 (actor); aprueba la cuenta 2 (creada): al ser distintas, el 4-ojos lo permite.
        var prop = await Cliente(actor).PostAsJsonAsync("/plataforma/planillas/parametros", monto);
        Assert.Equal(HttpStatusCode.Created, prop.StatusCode);
        var id = (await prop.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var apr = await Cliente(creada).PostAsync($"/plataforma/planillas/parametros/{id}/aprobar", null);
        Assert.Equal(HttpStatusCode.OK, apr.StatusCode);
    }

    [Fact]
    public void El_correo_lleva_la_clave_al_destinatario_y_codifica_el_nombre()
    {
        var o = new CorreoOpciones { Host = "smtp.test", Remitente = "no-responder@gente360.test", UrlBase = "https://g360.test/" };
        using var m = EnvioClaveTemporalSmtp.Construir(o, "nueva@plataforma.test", "<b>Ana</b>", "Clave&Temporal1");

        Assert.Equal("nueva@plataforma.test", Assert.Single(m.To.Mailboxes).Address);
        var html = m.HtmlBody;
        Assert.Contains("Clave&amp;Temporal1", html);
        Assert.Contains("&lt;b&gt;Ana&lt;/b&gt;", html);
        Assert.DoesNotContain("<b>Ana</b>", html);
        Assert.Contains("https://g360.test/login", html);
    }

    [Fact]
    public void El_aviso_va_en_copia_oculta_y_no_lleva_clave()
    {
        var o = new CorreoOpciones { Host = "smtp.test", Remitente = "no-responder@gente360.test" };
        using var m = EnvioClaveTemporalSmtp.ConstruirAviso(o, ["uno@plataforma.test", "dos@plataforma.test"], "nueva@plataforma.test", "Nueva");

        Assert.Empty(m.To);
        Assert.Equal(["uno@plataforma.test", "dos@plataforma.test"], m.Bcc.Mailboxes.Select(x => x.Address));
        Assert.Contains("nueva@plataforma.test", m.HtmlBody);
        Assert.DoesNotContain("clave temporal", m.HtmlBody, StringComparison.OrdinalIgnoreCase);
    }
}
