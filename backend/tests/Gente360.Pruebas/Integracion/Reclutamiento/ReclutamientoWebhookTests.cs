using System.Net;
using System.Security.Cryptography;
using System.Text;
using Gente360.Api.Endpoints;
using Gente360.Dominio.Reclutamiento;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gente360.Pruebas.Integracion;

public class ReclutamientoWebhookTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Secreto = "secreto-webhook-reclutamiento-pruebas-0123456789";

    private sealed class ClienteRs : IClienteReclutamiento
    {
        public int Llamadas;
        public Task<EstadoRs> EstadoAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<ResultadoPut> PutUnidadesAsync(IReadOnlyList<UnidadRs> u, bool t, CancellationToken ct) => throw new NotSupportedException();
        public Task<ResultadoPut> PutPlazasAsync(IReadOnlyList<PlazaRs> p, bool t, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<SeleccionadoRs>> SeleccionadosPendientesAsync(DateOnly? d, CancellationToken ct) => throw new NotSupportedException();
        public Task<(SeleccionadoRs dto, string jsonCrudo)> SeleccionadoAsync(string concurso, CancellationToken ct)
        {
            Interlocked.Increment(ref Llamadas);
            var dto = new SeleccionadoRs(concurso, "externo", "adjudicado", "2026-12-20T03:44:08Z", null, null,
                new SeleccionadoPlazaRs("P-1", "Profesional 1", null, null, null, null, null),
                new SeleccionadoPersonaRs("CAND-1", "Ana Mora", "1-1111-1111", null, null, null, null, null, null),
                88.5m, null, null);
            return Task.FromResult((dto, "{\"concurso\":\"" + concurso + "\",\"fuente\":\"rs\"}"));
        }
        public Task<(byte[] bytes, string contentType)> DescargarDocumentoAsync(string u, CancellationToken ct) => throw new NotSupportedException();
        public Task ConfirmarIngresoAsync(string c, IngresoRs i, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class ProcesadorQueFallaUnaVez(ISeleccionReclutamientoRepositorio repo) : IProcesadorSeleccion
    {
        public static int Intentos;
        public Task ProcesarAsync(string concurso, long institucionId, SeleccionadoRs dto, string jsonCrudo, CancellationToken ct)
        {
            if (Interlocked.Increment(ref Intentos) == 1) throw new InvalidOperationException("fallo simulado");
            return new Gente360.Infraestructura.Reclutamiento.ProcesadorSeleccion(repo, TimeProvider.System)
                .ProcesarAsync(concurso, institucionId, dto, jsonCrudo, ct);
        }
    }

    private sealed class Fabrica(string cadenaApp, bool habilitado, string secreto, long inst, ClienteRs cliente, bool procesadorFalla = false)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Gente360"] = cadenaApp,
                ["Almacen:Ruta"] = FabricaApi.RutaAlmacen,
                ["Jwt:Secreto"] = "secreto-de-pruebas-solo-para-tests-0123456789",
                ["Reclutamiento:Habilitado"] = habilitado.ToString(),
                ["Reclutamiento:BaseUrl"] = "http://localhost:9",
                ["Reclutamiento:SecretoWebhook"] = secreto,
                ["Reclutamiento:InstitucionId"] = inst.ToString(),
            }));
            builder.ConfigureTestServices(s =>
            {
                s.RemoveAll<IClienteReclutamiento>();
                s.AddSingleton<IClienteReclutamiento>(cliente);
                if (procesadorFalla)
                {
                    s.RemoveAll<IProcesadorSeleccion>();
                    s.AddScoped<IProcesadorSeleccion, ProcesadorQueFallaUnaVez>();
                }
            });
        }
    }

    private static string Firma(string secreto, string fecha, byte[] cuerpo) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto),
            Encoding.UTF8.GetBytes(fecha + ".").Concat(cuerpo).ToArray()));

    private static string Ahora() => DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

    private static byte[] Aviso(string id, string evento, string concurso) =>
        Encoding.UTF8.GetBytes("{\"id\":\"" + id + "\",\"evento\":\"" + evento + "\",\"ocurrido\":\"2026-12-20T03:44:08Z\",\"ambiente\":\"demo\"," +
            "\"datos\":{\"concurso\":\"" + concurso + "\",\"resultado\":\"" + (evento == "concurso.desierto" ? "desierto" : "adjudicado") +
            "\",\"fechaCierre\":\"2026-12-20T03:44:08Z\",\"motivo\":\"sin elegibles\",\"plaza\":{\"codigo\":\"P-1\",\"cargo\":\"Profesional 1\"}}}");

    private static HttpRequestMessage Peticion(byte[] cuerpo, string? firma, string? fecha)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, ReclutamientoWebhookEndpoints.Ruta) { Content = new ByteArrayContent(cuerpo) };
        req.Content.Headers.ContentType = new("application/json");
        if (firma is not null) req.Headers.TryAddWithoutValidation(ReclutamientoWebhookEndpoints.CabeceraFirma, firma);
        if (fecha is not null) req.Headers.TryAddWithoutValidation(ReclutamientoWebhookEndpoints.CabeceraFecha, fecha);
        return req;
    }

    private static HttpRequestMessage Valida(byte[] cuerpo)
    {
        var f = Ahora();
        return Peticion(cuerpo, Firma(Secreto, f, cuerpo), f);
    }

    [Fact]
    public async Task Firma_invalida_o_ausente_da_401_y_no_persiste_nada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("rwh-401");
        var cli = new ClienteRs();
        using var fab = new Fabrica(pg.CadenaApp, true, Secreto, inst, cli);
        var c = fab.CreateClient();
        var cuerpo = Aviso("rwh-401-e1", "concurso.adjudicado", "C-401");

        Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(Peticion(cuerpo, "sha256=deadbeef", Ahora()))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(Peticion(cuerpo, null, Ahora()))).StatusCode);
        // Firmado con otro secreto.
        var f = Ahora();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(Peticion(cuerpo, Firma("otro", f, cuerpo), f))).StatusCode);

        await using var db = d.Admin();
        Assert.False(await db.SeleccionesReclutamiento.AnyAsync(x => x.InstitucionId == inst));
        Assert.False(await db.Set<EventoReclutamientoRecibido>().AnyAsync(x => x.InstitucionId == inst));
        Assert.Equal(0, cli.Llamadas);
    }

    [Fact]
    public async Task Fecha_vieja_da_401_aunque_la_firma_sea_valida()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("rwh-old");
        using var fab = new Fabrica(pg.CadenaApp, true, Secreto, inst, new ClienteRs());
        var cuerpo = Aviso("rwh-old-e1", "concurso.adjudicado", "C-OLD");
        var vieja = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds().ToString();

        var r = await fab.CreateClient().SendAsync(Peticion(cuerpo, Firma(Secreto, vieja, cuerpo), vieja));

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        await using var db = d.Admin();
        Assert.False(await db.SeleccionesReclutamiento.AnyAsync(x => x.InstitucionId == inst));
    }

    [Fact]
    public async Task Deshabilitado_o_sin_secreto_da_503_sin_procesar()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("rwh-off");
        var cuerpo = Aviso("rwh-off-e1", "concurso.adjudicado", "C-OFF");
        var f = Ahora();
        using (var fab = new Fabrica(pg.CadenaApp, false, Secreto, inst, new ClienteRs()))
            Assert.Equal(HttpStatusCode.ServiceUnavailable,
                (await fab.CreateClient().SendAsync(Peticion(cuerpo, Firma(Secreto, f, cuerpo), f))).StatusCode);
        // Secreto en blanco: una firma calculada con secreto vacio tampoco pasa.
        using (var fab = new Fabrica(pg.CadenaApp, true, "", inst, new ClienteRs()))
            Assert.Equal(HttpStatusCode.ServiceUnavailable,
                (await fab.CreateClient().SendAsync(Peticion(cuerpo, Firma("", f, cuerpo), f))).StatusCode);

        await using var db = d.Admin();
        Assert.False(await db.SeleccionesReclutamiento.AnyAsync(x => x.InstitucionId == inst));
    }

    [Fact]
    public async Task Adjudicado_valido_crea_Pendiente_con_payload_y_el_mismo_id_dos_veces_procesa_una_sola()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("rwh-ok");
        var cli = new ClienteRs();
        using var fab = new Fabrica(pg.CadenaApp, true, Secreto, inst, cli);
        var c = fab.CreateClient();
        var cuerpo = Aviso("rwh-ok-e1", "concurso.adjudicado", "C-OK");

        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(Valida(cuerpo))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(Valida(cuerpo))).StatusCode);

        await using var db = d.Admin();
        var s = await db.SeleccionesReclutamiento.AsNoTracking().SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal("C-OK", s.Concurso);
        Assert.Equal(EstadoLocalSeleccion.Pendiente, s.EstadoLocal);
        Assert.Equal(ResultadoSeleccion.Adjudicado, s.Resultado);
        Assert.Equal("1-1111-1111", s.Identificacion);
        Assert.Contains("\"fuente\"", s.Payload);
        Assert.Equal(1, await db.Set<EventoReclutamientoRecibido>().CountAsync(x => x.InstitucionId == inst));
        Assert.Equal(1, cli.Llamadas); // el segundo envio no reprocesa
    }

    [Fact]
    public async Task Desierto_deja_fila_Desierto_con_motivo_sin_consultar_a_RS()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("rwh-des");
        var cli = new ClienteRs();
        using var fab = new Fabrica(pg.CadenaApp, true, Secreto, inst, cli);

        var r = await fab.CreateClient().SendAsync(Valida(Aviso("rwh-des-e1", "concurso.desierto", "C-DES")));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = d.Admin();
        var s = await db.SeleccionesReclutamiento.AsNoTracking().SingleAsync(x => x.InstitucionId == inst);
        Assert.Equal(EstadoLocalSeleccion.Desierto, s.EstadoLocal);
        Assert.Equal(ResultadoSeleccion.Desierto, s.Resultado);
        Assert.Equal("sin elegibles", s.Motivo);
        Assert.Null(s.Identificacion);
        Assert.Equal(0, cli.Llamadas);
    }

    [Fact]
    public async Task Intake_que_falla_no_marca_el_evento_visto_y_la_reentrega_reprocesa()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("rwh-fail");
        ProcesadorQueFallaUnaVez.Intentos = 0;
        using var fab = new Fabrica(pg.CadenaApp, true, Secreto, inst, new ClienteRs(), procesadorFalla: true);
        var c = fab.CreateClient();
        var cuerpo = Aviso("rwh-fail-e1", "concurso.adjudicado", "C-FAIL");

        HttpStatusCode primero;
        try { primero = (await c.SendAsync(Valida(cuerpo))).StatusCode; }
        catch (InvalidOperationException) { primero = HttpStatusCode.InternalServerError; }
        Assert.NotEqual(HttpStatusCode.OK, primero);
        await using (var db = d.Admin())
        {
            Assert.False(await db.Set<EventoReclutamientoRecibido>().AnyAsync(x => x.InstitucionId == inst));
            Assert.False(await db.SeleccionesReclutamiento.AnyAsync(x => x.InstitucionId == inst));
        }

        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(Valida(cuerpo))).StatusCode);

        await using var chk = d.Admin();
        Assert.Equal(1, await chk.SeleccionesReclutamiento.CountAsync(x => x.InstitucionId == inst));
        Assert.Equal(1, await chk.Set<EventoReclutamientoRecibido>().CountAsync(x => x.InstitucionId == inst));
    }
}
