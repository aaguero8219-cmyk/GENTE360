using System.Net;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Integracion;

/// <summary>Compuerta de step-up en la aprobacion de vacaciones (clave / TOTP anti-replay / bitacora).</summary>
public class StepUpGateTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Secreto = "JBSWY3DPEHPK3PXP";
    private const string Clave = "Cl4ve-Segura-1";

    private sealed record Mundo(DatosTenant D, long Inst, HttpClient C, long Sol1, long Sol2, long Aprobador);

    private async Task<Mundo> Armar(string codigo, ModoStepUp modo, bool conTotp)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await VacSiembra.Unidad(d, inst, "R", null);
        var pSol = await VacSiembra.Persona(d, inst, codigo + "-s", u);
        var s1 = await VacSiembra.Solicitud(d, inst, pSol, new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 5), 5);
        var s2 = await VacSiembra.Solicitud(d, inst, pSol, new DateOnly(2027, 4, 5), new DateOnly(2027, 4, 9), 5);
        var pApr = await VacSiembra.Persona(d, inst, codigo + "-a", null, false);
        await VacSiembra.Aprobador(d, inst, u, pApr);

        // Una sola fabrica: el protector que cifra el secreto debe ser el mismo que lo descifra (llaves efimeras).
        var fabrica = new FabricaApi(pg.CadenaApp);
        var protector = fabrica.Services.GetRequiredService<IProtectorSecretos>();
        var uid = await d.UsuarioConCredenciales(inst, codigo + "@a.test", pApr, Clave, conTotp ? Secreto : null, protector);

        await using (var db = d.Admin())
        {
            db.Set<ParametrosStepUp>().Add(new ParametrosStepUp { InstitucionId = inst, Modo = modo });
            await db.SaveChangesAsync();
        }
        var c = fabrica.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", uid.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return new Mundo(d, inst, c, s1, s2, uid);
    }

    private static Task<HttpResponseMessage> Aprobar(Mundo m, long sol, string? metodo, string? codigo)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/vacaciones/{sol}/aprobar");
        if (metodo is not null) req.Headers.Add("X-StepUp-Metodo", metodo);
        if (codigo is not null) req.Headers.Add("X-StepUp-Codigo", codigo);
        return m.C.SendAsync(req);
    }

    private static async Task<EstadoSolicitud> Estado(Mundo m, long sol)
    {
        await using var db = m.D.Admin();
        return (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == sol)).Estado;
    }

    private static async Task<bool> Bitacora(Mundo m, string accion, long sol)
    {
        await using var db = m.D.Admin();
        return await db.Bitacora.AnyAsync(b => b.Accion == accion && b.EntidadId == sol.ToString() && b.Entidad == "vacaciones");
    }

    [Fact]
    public async Task Sin_cabeceras_400_y_sigue_pendiente()
    {
        var m = await Armar("su-sin", ModoStepUp.Clave, false);
        var r = await Aprobar(m, m.Sol1, null, null);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(EstadoSolicitud.Solicitada, await Estado(m, m.Sol1));
        Assert.True(await Bitacora(m, "stepup_fallido", m.Sol1));
    }

    [Fact]
    public async Task Clave_correcta_aprueba_y_audita()
    {
        var m = await Armar("su-ok", ModoStepUp.Clave, false);
        var r = await Aprobar(m, m.Sol1, "clave", Clave);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(EstadoSolicitud.Aprobada, await Estado(m, m.Sol1));
        Assert.True(await Bitacora(m, "stepup_confirmado", m.Sol1));
    }

    [Fact]
    public async Task Clave_incorrecta_400_y_sigue_pendiente()
    {
        var m = await Armar("su-mal", ModoStepUp.Clave, false);
        var r = await Aprobar(m, m.Sol1, "clave", "otra-clave");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(EstadoSolicitud.Solicitada, await Estado(m, m.Sol1));
        Assert.True(await Bitacora(m, "stepup_fallido", m.Sol1));
    }

    [Fact]
    public async Task Totp_valido_aprueba_y_el_reuso_es_400()
    {
        var m = await Armar("su-totp", ModoStepUp.ClaveOTotp, true);
        var codigo = TotpServicio.Generar(Secreto);

        Assert.Equal(HttpStatusCode.OK, (await Aprobar(m, m.Sol1, "totp", codigo)).StatusCode);
        Assert.Equal(EstadoSolicitud.Aprobada, await Estado(m, m.Sol1));

        var replay = await Aprobar(m, m.Sol2, "totp", codigo);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal(EstadoSolicitud.Solicitada, await Estado(m, m.Sol2));
        Assert.True(await Bitacora(m, "stepup_fallido", m.Sol2));
    }

    [Fact]
    public async Task Modo_clave_rechaza_metodo_totp()
    {
        var m = await Armar("su-modo", ModoStepUp.Clave, true);
        var r = await Aprobar(m, m.Sol1, "totp", TotpServicio.Generar(Secreto));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(EstadoSolicitud.Solicitada, await Estado(m, m.Sol1));
    }

    [Fact]
    public async Task Totp_sin_mfa_habilitado_403()
    {
        var m = await Armar("su-nomfa", ModoStepUp.ClaveOTotp, false);
        var r = await Aprobar(m, m.Sol1, "totp", "123456");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(EstadoSolicitud.Solicitada, await Estado(m, m.Sol1));
    }
}
