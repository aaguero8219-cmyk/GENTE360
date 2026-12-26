using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Seguridad;

/// <summary>Metadato del endpoint: exige que el modulo este activo en la institucion de la sesion.</summary>
public sealed record ModuloRequerido(string Clave);

public static class FiltroModulo
{
    /// <summary>
    /// Filtro de grupo: responde 403 si la institucion de la sesion no tiene el modulo activo (o si no hay institucion:
    /// la plataforma no entra). Va DESPUES de la autenticacion y ANTES del filtro de permiso. Solo para modulos nuevos:
    /// los ocho existentes no se bloquean todavia (las instituciones de demostracion no tienen completas sus listas).
    /// </summary>
    public static RouteGroupBuilder RequiereModulo(this RouteGroupBuilder g, string clave)
    {
        g.WithMetadata(new ModuloRequerido(clave));
        return g.AddEndpointFilter(async (ctx, next) =>
        {
            var sp = ctx.HttpContext.RequestServices;
            if (sp.GetRequiredService<ContextoInstitucionPeticion>().InstitucionId is not { } inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var json = await sp.GetRequiredService<Gente360DbContext>().Instituciones.AsNoTracking()
                .Where(i => i.Id == inst).Select(i => i.ModulosJson).FirstOrDefaultAsync(ctx.HttpContext.RequestAborted);
            return ModulosInstitucion.Activo(json ?? "[]", clave)
                ? await next(ctx)
                : Results.Json(new { error = "El m\u00f3dulo no est\u00e1 activo para la instituci\u00f3n." }, statusCode: 403);
        });
    }
}
