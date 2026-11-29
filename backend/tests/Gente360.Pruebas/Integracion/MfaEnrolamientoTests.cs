using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Integracion;

public class MfaEnrolamientoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Clave = "Clave-Segura-123";
    private const string CodigoInst = "ifam-mfa-enrol";
    private long _institucionId;
    private FabricaApiJwt _fabrica = null!;
    private IProtectorSecretos _protector = null!;

    private Gente360DbContext Admin() =>
        new(new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(pg.CadenaAdmin).Options);

    public async Task InitializeAsync()
    {
        _fabrica = new FabricaApiJwt(pg.CadenaApp);
        _protector = _fabrica.Services.GetRequiredService<IProtectorSecretos>();
        await using var db = Admin();
        var inst = await db.Instituciones.FirstOrDefaultAsync(i => i.Codigo == CodigoInst);
        if (inst is null)
        {
            inst = new Institucion { Codigo = CodigoInst, Nombre = "IFAM mfa enrol", Tipo = TipoInstitucion.Publico, PaqueteNormativo = "x" };
            db.Instituciones.Add(inst);
            await db.SaveChangesAsync();
        }
        _institucionId = inst.Id;
    }

    public Task DisposeAsync() { _fabrica.Dispose(); return Task.CompletedTask; }

    private record LoginResp(bool RequiereMfa, string? Reto, string? Token);
    private record IniciarResp(string SecretoBase32, string UriProvisionamiento);

    private async Task<(HttpClient Cliente, string Correo)> UsuarioAutenticado(bool mfa = false)
    {
        var correo = $"enrol-{Guid.NewGuid():N}@ifam.test";
        await using (var db = Admin())
        {
            db.Usuarios.Add(new Usuario
            {
                InstitucionId = _institucionId, Correo = correo, Nombre = "Enrol", ContrasenaHash = HashContrasena.Hash(Clave),
                MfaHabilitado = mfa, TotpSecret = mfa ? _protector.Cifrar(TotpServicio.NuevoSecreto()) : null,
            });
            await db.SaveChangesAsync();
        }
        // Sin MFA al login, para obtener el token directamente; si mfa=true se emite el token sin pasar por el reto.
        var c = _fabrica.CreateClient();
        if (mfa)
        {
            await using var db = Admin();
            await db.Usuarios.Where(u => u.Correo == correo).ExecuteUpdateAsync(s => s.SetProperty(u => u.MfaHabilitado, false));
        }
        var login = await c.PostAsJsonAsync("/auth/login", new { correo, contrasena = Clave, codigoInstitucion = CodigoInst });
        var r = await login.Content.ReadFromJsonAsync<LoginResp>();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", r!.Token);
        if (mfa)
        {
            await using var db = Admin();
            await db.Usuarios.Where(u => u.Correo == correo).ExecuteUpdateAsync(s => s.SetProperty(u => u.MfaHabilitado, true));
        }
        return (c, correo);
    }

    private async Task<Usuario> Leer(string correo)
    {
        await using var db = Admin();
        return await db.Usuarios.AsNoTracking().SingleAsync(u => u.Correo == correo);
    }

    [Fact]
    public async Task Iniciar_cifra_el_secreto_y_no_habilita()
    {
        var (c, correo) = await UsuarioAutenticado();
        var resp = await c.PostAsync("/me/mfa/iniciar", null);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var cuerpo = (await resp.Content.ReadFromJsonAsync<IniciarResp>())!;
        Assert.StartsWith("otpauth://totp/", cuerpo.UriProvisionamiento);

        var u = await Leer(correo);
        Assert.False(u.MfaHabilitado);
        Assert.False(string.IsNullOrEmpty(u.TotpSecret));
        Assert.NotEqual(cuerpo.SecretoBase32, u.TotpSecret);
        Assert.DoesNotContain(cuerpo.SecretoBase32, u.TotpSecret!);
        Assert.Equal(cuerpo.SecretoBase32, _protector.Descifrar(u.TotpSecret));
        Assert.Null(u.TotpUltimoStep);
    }

    [Fact]
    public async Task Confirmar_con_codigo_valido_habilita()
    {
        var (c, correo) = await UsuarioAutenticado();
        var ini = (await (await c.PostAsync("/me/mfa/iniciar", null)).Content.ReadFromJsonAsync<IniciarResp>())!;

        var resp = await c.PostAsJsonAsync("/me/mfa/confirmar", new { codigo = TotpServicio.Generar(ini.SecretoBase32) });
        Assert.Equal(HttpStatusCode.NoContent, resp.StatusCode);

        var u = await Leer(correo);
        Assert.True(u.MfaHabilitado);
        Assert.NotNull(u.TotpUltimoStep);
    }

    [Fact]
    public async Task Confirmar_con_codigo_invalido_da_401_y_no_habilita()
    {
        var (c, correo) = await UsuarioAutenticado();
        var ini = (await (await c.PostAsync("/me/mfa/iniciar", null)).Content.ReadFromJsonAsync<IniciarResp>())!;
        var valido = TotpServicio.Generar(ini.SecretoBase32);
        var malo = valido == "000000" ? "111111" : "000000";

        var resp = await c.PostAsJsonAsync("/me/mfa/confirmar", new { codigo = malo });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var u = await Leer(correo);
        Assert.False(u.MfaHabilitado);
        Assert.False(string.IsNullOrEmpty(u.TotpSecret));
        Assert.Null(u.TotpUltimoStep);

        await using var db = Admin();
        Assert.Contains(await db.Bitacora.ToListAsync(),
            b => b.Accion == "mfa_enrolamiento_fallido" && b.EntidadId == u.Id.ToString());
    }

    private async Task<(HttpClient Cliente, string Correo, string Secreto)> UsuarioConMfaHabilitado()
    {
        var (c, correo) = await UsuarioAutenticado();
        var ini = (await (await c.PostAsync("/me/mfa/iniciar", null)).Content.ReadFromJsonAsync<IniciarResp>())!;
        var ok = await c.PostAsJsonAsync("/me/mfa/confirmar", new { codigo = TotpServicio.Generar(ini.SecretoBase32) });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        return (c, correo, ini.SecretoBase32);
    }

    [Fact]
    public async Task Desactivar_con_codigo_incorrecto_o_sin_codigo_da_400_y_conserva_mfa()
    {
        var (c, correo, _) = await UsuarioConMfaHabilitado();
        var antes = (await Leer(correo)).TotpSecret;

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/mfa/desactivar", new { codigo = "000000" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/mfa/desactivar", new { })).StatusCode);

        var u = await Leer(correo);
        Assert.True(u.MfaHabilitado);
        Assert.Equal(antes, u.TotpSecret);
    }

    [Fact]
    public async Task Desactivar_con_codigo_valido_borra_secreto_y_deshabilita()
    {
        var (c, correo, secreto) = await UsuarioConMfaHabilitado();
        // El codigo del paso actual ya se uso al confirmar (anti-replay): se usa el del paso siguiente.
        var codigo = TotpServicio.Generar(secreto, DateTime.UtcNow.AddSeconds(30));
        var resp = await c.PostAsJsonAsync("/me/mfa/desactivar", new { codigo });
        Assert.Equal(HttpStatusCode.NoContent, resp.StatusCode);

        var u = await Leer(correo);
        Assert.False(u.MfaHabilitado);
        Assert.Null(u.TotpSecret);
        Assert.Null(u.TotpUltimoStep);
    }

    [Fact]
    public async Task Desactivar_sin_mfa_habilitado_da_409()
    {
        var (c, _) = await UsuarioAutenticado();
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/me/mfa/desactivar", new { codigo = "123456" })).StatusCode);
    }

    [Fact]
    public async Task Confirmar_sin_enrolamiento_pendiente_da_409()
    {
        var (c, _) = await UsuarioAutenticado();
        var resp = await c.PostAsJsonAsync("/me/mfa/confirmar", new { codigo = "123456" });
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Iniciar_cuando_ya_habilitado_da_409()
    {
        var (c, correo) = await UsuarioAutenticado(mfa: true);
        var antes = (await Leer(correo)).TotpSecret;
        var resp = await c.PostAsync("/me/mfa/iniciar", null);
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Equal(antes, (await Leer(correo)).TotpSecret);
    }

    private record EstadoResp(bool Habilitado);

    [Fact]
    public async Task Estado_refleja_si_mfa_esta_habilitado()
    {
        var (c, _) = await UsuarioAutenticado();
        var antes = await c.GetAsync("/me/mfa");
        Assert.Equal(HttpStatusCode.OK, antes.StatusCode);
        Assert.False((await antes.Content.ReadFromJsonAsync<EstadoResp>())!.Habilitado);

        var ini = (await (await c.PostAsync("/me/mfa/iniciar", null)).Content.ReadFromJsonAsync<IniciarResp>())!;
        Assert.False((await (await c.GetAsync("/me/mfa")).Content.ReadFromJsonAsync<EstadoResp>())!.Habilitado);
        Assert.Equal(HttpStatusCode.NoContent,
            (await c.PostAsJsonAsync("/me/mfa/confirmar", new { codigo = TotpServicio.Generar(ini.SecretoBase32) })).StatusCode);
        Assert.True((await (await c.GetAsync("/me/mfa")).Content.ReadFromJsonAsync<EstadoResp>())!.Habilitado);
    }

    [Fact]
    public async Task Confirmar_con_codigos_invalidos_repetidos_se_limita_con_429()
    {
        using var fabrica = new FabricaApiJwt(pg.CadenaApp, mfaPorMinuto: 3);
        var correo = $"lim-{Guid.NewGuid():N}@ifam.test";
        await using (var db = Admin())
        {
            db.Usuarios.Add(new Usuario
            {
                InstitucionId = _institucionId, Correo = correo, Nombre = "Lim", ContrasenaHash = HashContrasena.Hash(Clave),
            });
            await db.SaveChangesAsync();
        }
        var c = fabrica.CreateClient();
        var login = await c.PostAsJsonAsync("/auth/login", new { correo, contrasena = Clave, codigoInstitucion = CodigoInst });
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<LoginResp>())!.Token);

        HttpStatusCode ultimo = default;
        for (var i = 0; i < 4; i++)
            ultimo = (await c.PostAsJsonAsync("/me/mfa/confirmar", new { codigo = "000000" })).StatusCode;
        Assert.Equal(HttpStatusCode.TooManyRequests, ultimo);
    }

    [Fact]
    public async Task Sin_token_da_401()
    {
        var resp = await _fabrica.CreateClient().PostAsync("/me/mfa/iniciar", null);
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }
}
