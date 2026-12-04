using System.Net;
using System.Text;
using Gente360.Dominio.Firma;
using Gente360.Infraestructura.Firma;
using Microsoft.Extensions.Options;

namespace Gente360.Pruebas.Unidad;

public class ClienteRubricaTests
{
    private sealed class Falso(Func<HttpRequestMessage, byte[]?, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? Peticion;
        public byte[]? Cuerpo;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Peticion = r;
            Cuerpo = r.Content is null ? null : await r.Content.ReadAsByteArrayAsync(ct);
            return responder(r, Cuerpo);
        }
    }

    private static ClienteRubrica Crear(Falso h) => new(new HttpClient(h),
        Options.Create(new RubricaOpciones { BaseUrl = "https://rubrica.test", ClaveApi = "clave-123" }));

    private static HttpResponseMessage Json(HttpStatusCode s, string json) =>
        new(s) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Crear_arma_multipart_con_archivos_y_datos_y_clave()
    {
        var h = new Falso((_, _) => Json(HttpStatusCode.Created, """{"codigo":"PQ-1","urlFirma":"https://r/firmar/PQ-1"}"""));
        var datos = new DatosPaquete("T", "REF-1", ["1-0111-0222"], "https://g/ret", new DateOnly(2026, 12, 31), null);

        var r = await Crear(h).CrearPaqueteAsync([1, 2, 3], "a.pdf", datos, default);

        Assert.Equal("PQ-1", r.Codigo);
        Assert.Equal("https://r/firmar/PQ-1", r.UrlFirma);
        Assert.Equal(HttpMethod.Post, h.Peticion!.Method);
        Assert.Equal("https://rubrica.test/api/integracion/paquetes", h.Peticion.RequestUri!.ToString());
        Assert.Equal("clave-123", h.Peticion.Headers.GetValues("X-Api-Key").Single());
        var texto = Encoding.UTF8.GetString(h.Cuerpo!);
        Assert.Contains("name=archivos", texto);
        Assert.Contains("filename=a.pdf", texto);
        Assert.Contains("name=datos", texto);
        Assert.Contains("\"referenciaExterna\":\"REF-1\"", texto);
        Assert.Contains("\"urlRetorno\":\"https://g/ret\"", texto);
        Assert.Contains("1-0111-0222", texto);
        Assert.Contains("2026-12-31", texto);
    }

    [Fact]
    public async Task Crear_con_error_lanza_con_estado()
    {
        var h = new Falso((_, _) => Json(HttpStatusCode.BadRequest, """{"error":"x"}"""));
        var ex = await Assert.ThrowsAsync<ErrorRubricaException>(() =>
            Crear(h).CrearPaqueteAsync([1], "a.pdf", new DatosPaquete("T", "R", ["1"], "https://g", null, null), default));
        Assert.Equal(400, ex.Estado);
    }

    [Fact]
    public async Task ObtenerEstado_mapea_estado_y_documentos()
    {
        var h = new Falso((_, _) => Json(HttpStatusCode.OK, """
            {"codigo":"PQ-1","estado":"Completado","documentos":[{"orden":1,"titulo":"t","nombreArchivo":"a.pdf","estado":"Firmado","motivoRechazo":null,"sha256":"abc"}]}
            """));
        var e = await Crear(h).ObtenerEstadoAsync("PQ-1", default);
        Assert.Equal(HttpMethod.Get, h.Peticion!.Method);
        Assert.EndsWith("/api/integracion/paquetes/PQ-1", h.Peticion.RequestUri!.AbsolutePath);
        Assert.Equal("Completado", e.Estado);
        var d = Assert.Single(e.Documentos);
        Assert.Equal(1, d.Orden);
        Assert.Equal("Firmado", d.Estado);
        Assert.Equal("abc", d.Sha256);
    }

    [Fact]
    public async Task Descargar_devuelve_bytes()
    {
        var h = new Falso((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([9, 8, 7]) });
        var b = await Crear(h).DescargarDocumentoAsync("PQ-1", 2, default);
        Assert.Equal(new byte[] { 9, 8, 7 }, b);
        Assert.EndsWith("/api/integracion/paquetes/PQ-1/documentos/2", h.Peticion!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Cancelar_hace_post_a_cancelar()
    {
        var h = new Falso((_, _) => new HttpResponseMessage(HttpStatusCode.NoContent));
        await Crear(h).CancelarAsync("PQ-1", default);
        Assert.Equal(HttpMethod.Post, h.Peticion!.Method);
        Assert.EndsWith("/api/integracion/paquetes/PQ-1/cancelar", h.Peticion.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Cancelar_409_lanza()
    {
        var h = new Falso((_, _) => Json(HttpStatusCode.Conflict, "{}"));
        var ex = await Assert.ThrowsAsync<ErrorRubricaException>(() => Crear(h).CancelarAsync("PQ-1", default));
        Assert.Equal(409, ex.Estado);
    }
}
