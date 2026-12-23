using System.Net;
using System.Text;
using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Reclutamiento;
using Microsoft.Extensions.Options;
using Xunit;

namespace Gente360.Pruebas.Unidad.Reclutamiento;

public class ClienteReclutamientoTests
{
    private sealed class Falso(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Peticiones { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Peticiones.Add(r);
            return Task.FromResult(f(r));
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode s, string json)
        => new(s) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (ClienteReclutamiento c, Falso h) Crear(Func<HttpRequestMessage, HttpResponseMessage> f,
        string? cfId = null, string? cfSecreto = null, string baseUrl = "https://rs.test/api/integracion/v1")
    {
        var h = new Falso(f);
        var o = new ReclutamientoOpciones { Habilitado = true, BaseUrl = baseUrl, Llave = "llave-123", CfAccessClientId = cfId, CfAccessClientSecret = cfSecreto };
        return (new ClienteReclutamiento(new HttpClient(h), Options.Create(o)), h);
    }

    [Fact]
    public async Task Envia_bearer_y_sin_cf_cuando_estan_en_blanco()
    {
        var (c, h) = Crear(_ => Json(HttpStatusCode.OK, """{"ok":true,"api":"x","version":1,"ambiente":"demo","hora":"h"}"""), "", "");
        var e = await c.EstadoAsync(default);
        Assert.True(e.Ok);
        var r = h.Peticiones[0];
        Assert.Equal("Bearer", r.Headers.Authorization!.Scheme);
        Assert.Equal("llave-123", r.Headers.Authorization.Parameter);
        Assert.False(r.Headers.Contains("CF-Access-Client-Id"));
        Assert.False(r.Headers.Contains("CF-Access-Client-Secret"));
        Assert.Equal("https://rs.test/api/integracion/v1/estado", r.RequestUri!.ToString());
    }

    [Fact]
    public async Task Envia_cabeceras_cf_access_cuando_estan_configuradas()
    {
        var (c, h) = Crear(_ => Json(HttpStatusCode.OK, """{"ok":true,"api":"x","version":1,"ambiente":"demo","hora":"h"}"""), "id1", "sec1");
        await c.EstadoAsync(default);
        var r = h.Peticiones[0];
        Assert.Equal("id1", r.Headers.GetValues("CF-Access-Client-Id").Single());
        Assert.Equal("sec1", r.Headers.GetValues("CF-Access-Client-Secret").Single());
    }

    [Fact]
    public void BaseUrl_en_blanco_lanza_mensaje_claro()
    {
        var o = new ReclutamientoOpciones { Habilitado = true, BaseUrl = "", Llave = "k" };
        var ex = Assert.Throws<InvalidOperationException>(() => new ClienteReclutamiento(new HttpClient(new Falso(_ => new HttpResponseMessage())), Options.Create(o)));
        Assert.Contains("BaseUrl", ex.Message);
    }

    [Fact]
    public async Task PutPlazas_200_se_deserializa_y_envia_todoONada()
    {
        string? cuerpo = null;
        var (c, h) = Crear(r =>
        {
            cuerpo = r.Content!.ReadAsStringAsync().Result;
            return Json(HttpStatusCode.OK, """{"ok":true,"creados":1,"actualizados":2,"rechazados":[]}""");
        });
        var res = await c.PutPlazasAsync([new PlazaRs("P-1", "Cargo", "Clase", "UTI", "Vacante", null, null, null, null)], true, default);
        Assert.True(res.Ok);
        Assert.Equal(1, res.Creados);
        Assert.Equal(2, res.Actualizados);
        Assert.Empty(res.Rechazados);
        Assert.Equal(HttpMethod.Put, h.Peticiones[0].Method);
        Assert.EndsWith("/plazas", h.Peticiones[0].RequestUri!.AbsolutePath);
        Assert.Contains("\"todoONada\":true", cuerpo);
        Assert.Contains("\"plazas\":[", cuerpo);
        Assert.Contains("\"codigo\":\"P-1\"", cuerpo);
    }

    [Fact]
    public async Task Put_422_lanza_excepcion_con_detalle()
    {
        var (c, _) = Crear(_ => Json((HttpStatusCode)422,
            """{"error":"Hay elementos inv\u00e1lidos","detalle":[{"indice":1,"codigo":"P-901","error":"unidad no existe"}]}"""));
        var ex = await Assert.ThrowsAsync<ErrorReclutamientoException>(() =>
            c.PutPlazasAsync([new PlazaRs("P-901", "C", "C", "X", "Vacante", null, null, null, null)], true, default));
        Assert.Equal(422, ex.Estado);
        Assert.Contains("inv\u00e1lidos", ex.Mensaje);
        var d = Assert.Single(ex.Detalle!);
        Assert.Equal(1, d.Indice);
        Assert.Equal("P-901", d.Codigo);
        Assert.Equal("unidad no existe", d.Error);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(503)]
    public async Task Estados_401_y_503_lanzan_con_ese_estado(int estado)
    {
        var (c, _) = Crear(_ => Json((HttpStatusCode)estado, """{"error":"fallo rs"}"""));
        var ex = await Assert.ThrowsAsync<ErrorReclutamientoException>(() => c.EstadoAsync(default));
        Assert.Equal(estado, ex.Estado);
        Assert.Equal("fallo rs", ex.Mensaje);
        Assert.Null(ex.Detalle);
    }

    [Fact]
    public async Task Error_con_cuerpo_no_json_conserva_el_texto()
    {
        var (c, _) = Crear(_ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("bad gateway") });
        var ex = await Assert.ThrowsAsync<ErrorReclutamientoException>(() => c.EstadoAsync(default));
        Assert.Equal(502, ex.Estado);
        Assert.Equal("bad gateway", ex.Mensaje);
    }

    [Fact]
    public async Task Seleccionado_devuelve_dto_y_json_crudo_tolerando_campos_ausentes_y_nuevos()
    {
        const string crudo = """
        {"concurso":"RS-1","resultado":"adjudicado","campoNuevo":{"x":1},
         "persona":{"idCandidato":"C-1","nombre":"Ana","documentos":[{"id":"D1","tipo":"titulo","tieneArchivo":true,"urlArchivo":"/api/integracion/v1/documentos/D1/archivo","raro":5},{"id":"D2","tipo":"experiencia"}]},
         "puntaje":80,"nominaElegibles":[{"posicion":1,"idCandidato":"C-1","nombre":"Ana","puntaje":80}],"ingreso":null}
        """;
        var (c, h) = Crear(_ => Json(HttpStatusCode.OK, crudo));
        var (dto, json) = await c.SeleccionadoAsync("RS-1", default);
        Assert.Equal(crudo, json);
        Assert.Equal("RS-1", dto.Concurso);
        Assert.Null(dto.Plaza);
        Assert.Null(dto.Motivo);
        Assert.Null(dto.Ingreso);
        Assert.Equal(80m, dto.Puntaje);
        Assert.Equal(2, dto.Persona!.Documentos!.Count);
        Assert.Null(dto.Persona.Correo);
        Assert.True(dto.Persona.Documentos[0].TieneArchivo);
        Assert.Null(dto.Persona.Documentos[1].UrlArchivo);
        Assert.EndsWith("/seleccionados/RS-1", h.Peticiones[0].RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Seleccionados_pendientes_arma_query_con_desde()
    {
        var (c, h) = Crear(_ => Json(HttpStatusCode.OK, """{"seleccionados":[{"concurso":"A"},{"concurso":"B"}]}"""));
        var lista = await c.SeleccionadosPendientesAsync(new DateOnly(2026, 12, 1), default);
        Assert.Equal(2, lista.Count);
        Assert.Equal("?pendientes=true&desde=2026-12-01", h.Peticiones[0].RequestUri!.Query);
    }

    [Fact]
    public async Task DescargarDocumento_resuelve_url_absoluta_con_prefijo_demo_y_devuelve_bytes()
    {
        var (c, h) = Crear(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("application/pdf") } }
        }, baseUrl: "https://rs.test/demo/api/integracion/v1");
        var (bytes, tipo) = await c.DescargarDocumentoAsync("/api/integracion/v1/documentos/D1/archivo", default);
        Assert.Equal(new byte[] { 1, 2, 3 }, bytes);
        Assert.Equal("application/pdf", tipo);
        Assert.Equal("https://rs.test/demo/api/integracion/v1/documentos/D1/archivo", h.Peticiones[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task ConfirmarIngreso_hace_post_con_el_cuerpo()
    {
        string? cuerpo = null;
        var (c, h) = Crear(r =>
        {
            cuerpo = r.Content!.ReadAsStringAsync().Result;
            return Json(HttpStatusCode.OK, """{"ok":true}""");
        });
        await c.ConfirmarIngresoAsync("RS-1", new IngresoRs("nombrado", "2027-01-04", "E-1", null), default);
        Assert.Equal(HttpMethod.Post, h.Peticiones[0].Method);
        Assert.EndsWith("/seleccionados/RS-1/ingreso", h.Peticiones[0].RequestUri!.AbsolutePath);
        Assert.Contains("\"estado\":\"nombrado\"", cuerpo);
        Assert.Contains("\"fechaIngreso\":\"2027-01-04\"", cuerpo);
    }

    [Fact]
    public async Task ConfirmarIngreso_409_lanza()
    {
        var (c, _) = Crear(_ => Json(HttpStatusCode.Conflict, """{"error":"desierto"}"""));
        var ex = await Assert.ThrowsAsync<ErrorReclutamientoException>(() =>
            c.ConfirmarIngresoAsync("RS-1", new IngresoRs("nombrado", "2027-01-04", null, null), default));
        Assert.Equal(409, ex.Estado);
    }

    [Theory]
    [InlineData("https://evil.test/x")]
    [InlineData("//evil.test/x")]
    [InlineData("http://rs.test/api/integracion/v1/documentos/D1/archivo")]
    public async Task DescargarDocumento_otro_origen_lanza_y_no_envia(string url)
    {
        var (c, h) = Crear(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) });
        await Assert.ThrowsAsync<ErrorReclutamientoException>(() => c.DescargarDocumentoAsync(url, default));
        Assert.Empty(h.Peticiones);
    }

    [Fact]
    public async Task Seleccionados_acepta_arreglo_de_nivel_superior()
    {
        var (c, _) = Crear(_ => Json(HttpStatusCode.OK, """[{"concurso":"A"}]"""));
        Assert.Single(await c.SeleccionadosPendientesAsync(null, default));
    }

    [Fact]
    public async Task Cuerpo_2xx_ilegible_lanza_excepcion_tipada()
    {
        var (c, _) = Crear(_ => Json(HttpStatusCode.OK, "no es json"));
        await Assert.ThrowsAsync<ErrorReclutamientoException>(() => c.EstadoAsync(default));
    }

    [Fact]
    public async Task ConfirmarIngreso_no_envia_nulos()
    {
        string? cuerpo = null;
        var (c, _) = Crear(r => { cuerpo = r.Content!.ReadAsStringAsync().Result; return Json(HttpStatusCode.OK, "{}"); });
        await c.ConfirmarIngresoAsync("RS-1", new IngresoRs("renuncio", null, null, null), default);
        Assert.DoesNotContain("null", cuerpo);
    }
}
