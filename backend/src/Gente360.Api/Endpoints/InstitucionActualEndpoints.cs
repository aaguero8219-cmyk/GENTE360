using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Lectura (solo lectura) de la institucion del usuario autenticado: nombre, tipo, codigo, terminologia,
/// marca y modulos. Disponible para CUALQUIER usuario de la institucion (no solo admin).
/// Admin de plataforma (sin claim institucion_id): 204 No Content.
/// </summary>
public static class InstitucionActualEndpoints
{
    public sealed record InstitucionActual(
        string Nombre, string Tipo, string? Codigo, string TerminologiaJson, string MarcaJson, string ModulosJson);

    public static void MapInstitucionActual(this IEndpointRouteBuilder app)
    {
        app.MapGet("/me/institucion", async (Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } id) return Results.NoContent();
            var i = await db.Instituciones.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.Nombre, x.Tipo, x.Codigo, x.TerminologiaJson, x.MarcaJson, x.ModulosJson })
                .FirstOrDefaultAsync(ct);
            return i is null
                ? Results.NoContent()
                : Results.Ok(new InstitucionActual(i.Nombre, i.Tipo.ToString(), i.Codigo, i.TerminologiaJson, i.MarcaJson, i.ModulosJson));
        }).RequireAuthorization();
    }
}
