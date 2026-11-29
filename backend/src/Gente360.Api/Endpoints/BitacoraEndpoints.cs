using Gente360.Infraestructura.Persistencia;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Seguridad;

namespace Gente360.Api.Endpoints;

/// <summary>Lectura de la bitacora de la institucion del token. Requiere bitacora.ver (o admin).</summary>
public static class BitacoraEndpoints
{
    public const int TamanoMaximo = 50;

    public static void MapBitacora(this IEndpointRouteBuilder app)
    {
        app.MapGet("/bitacora", async (HttpContext http, ContextoInstitucionPeticion ctx, IBitacoraConsulta consulta,
            IAutorizacion autorizacion, int? pagina, int? tamano, DateTimeOffset? desde, DateTimeOffset? hasta,
            string? entidad, CancellationToken ct) =>
        {
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is null || !autorizacion.Puede(actor, "bitacora", "ver"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var filtro = new BitacoraFiltro(Math.Max(1, pagina ?? 1), Math.Clamp(tamano ?? 20, 1, TamanoMaximo),
                desde, hasta, entidad);
            return Results.Ok(await consulta.Listar(ctx.InstitucionId, filtro, ct));
        }).RequireAuthorization();
    }
}
