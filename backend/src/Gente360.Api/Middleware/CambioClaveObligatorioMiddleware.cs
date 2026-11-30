namespace Gente360.Api.Middleware;

/// <summary>
/// Mientras el JWT lleve debe_cambiar_clave, solo se permite cambiar la clave (POST /me/clave), /salud y /auth/*;
/// el resto responde 409 con code cambio_clave_requerido. Debe ir despues de UseAuthentication.
/// </summary>
public sealed class CambioClaveObligatorioMiddleware(RequestDelegate siguiente)
{
    public const string Claim = "debe_cambiar_clave";
    public const string Codigo = "cambio_clave_requerido";

    public async Task InvokeAsync(HttpContext http)
    {
        var valor = http.User.FindFirst(Claim)?.Value;
        if (string.Equals(valor, "true", StringComparison.OrdinalIgnoreCase) && !EsExenta(http.Request))
        {
            http.Response.StatusCode = StatusCodes.Status409Conflict;
            await http.Response.WriteAsJsonAsync(new
            {
                type = "about:blank",
                title = "Debe cambiar su contrase\u00f1a antes de continuar.",
                status = 409,
                code = Codigo,
            }, options: null, contentType: "application/problem+json");
            return;
        }
        await siguiente(http);
    }

    private static bool EsExenta(HttpRequest r)
    {
        var ruta = r.Path;
        if (HttpMethods.IsPost(r.Method) && ruta.StartsWithSegments("/me/clave", StringComparison.OrdinalIgnoreCase)) return true;
        if (ruta.StartsWithSegments("/salud", StringComparison.OrdinalIgnoreCase)) return true;
        return ruta.StartsWithSegments("/auth", StringComparison.OrdinalIgnoreCase);
    }
}
