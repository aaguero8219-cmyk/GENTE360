using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Middleware;

/// <summary>
/// Lee el claim institucion_id del usuario autenticado y lo expone en el contexto por peticion.
/// Sin claim (admin de plataforma o anonimo) queda null. Un claim presente pero invalido es 403.
/// Debe ir despues de UseAuthentication.
/// </summary>
public sealed class ResolucionInstitucionMiddleware(RequestDelegate siguiente)
{
    public const string Claim = "institucion_id";

    public async Task InvokeAsync(HttpContext http, ContextoInstitucionPeticion contexto)
    {
        var valor = http.User.FindFirst(Claim)?.Value;
        if (valor is not null)
        {
            if (!long.TryParse(valor, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            contexto.Establecer(id);
        }
        await siguiente(http);
    }
}
