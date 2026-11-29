using Gente360.Api.Seguridad;
using Gente360.Infraestructura.Seguridad;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Permisos efectivos del usuario autenticado (recurso.accion; ["*"] para admin con bypass). Solo para la UI:
/// el servidor autoriza siempre por su cuenta. Respaldo del claim "permisos" del JWT.
/// </summary>
public static class PermisosActualEndpoints
{
    public static void MapPermisosActual(this IEndpointRouteBuilder app)
    {
        app.MapGet("/me/permisos", async (HttpContext http, CancellationToken ct) =>
        {
            var usuario = await ActorHelper.CargarAsync(http, ct);
            return usuario is null ? Results.Unauthorized() : Results.Ok(PermisosEfectivos.De(usuario));
        }).RequireAuthorization();
    }
}
