using System.Net.Http.Json;
namespace Gente360.Pruebas.Integracion;

/// <summary>Ayudas de prueba para aprobar con la compuerta de step-up (metodo clave). Las cabeceras van POR peticion: no se
/// tocan los DefaultRequestHeaders del cliente compartido.</summary>
public static class StepUpHttp
{
    /// <summary>Clave con la que DatosTenant siembra a todo usuario que no trae una propia.</summary>
    public const string Clave = "Clave-Segura-123";

    public static Task<HttpResponseMessage> PostAprobarAsync(this HttpClient c, string url, string clave = Clave, HttpContent? body = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = body };
        req.Headers.Add("X-StepUp-Metodo", "clave");
        req.Headers.Add("X-StepUp-Codigo", clave);
        return c.SendAsync(req);
    }

    public static Task<HttpResponseMessage> PostAprobarJsonAsync<T>(this HttpClient c, string url, T cuerpo, string clave = Clave) =>
        c.PostAprobarAsync(url, clave, JsonContent.Create(cuerpo));
}
