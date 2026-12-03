using Gente360.Infraestructura.Persistencia;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Constancias, lado RH: emitir, listar, descargar y anular las de una persona de su poblacion.
/// Permiso <c>constancias.emitir</c> + alcance de poblacion; fuera de alcance o inexistente es 404.
/// </summary>
public static class ConstanciasEndpoints
{
    public static void MapConstancias(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}/constancias").RequireAuthorization();

        g.MapPost("/", async (long id, ConstanciasComun.EmitirPeticion a, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, IServicioConstancias servicio, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            return ConstanciasComun.Resultado(await servicio.EmitirAsync(inst, id, a.Tipo, actor.Id, ct));
        });

        g.MapGet("/", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IAlcancePoblacion alcance, IConstanciaRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            return Results.Ok((await repo.ListarDePersonaAsync(inst, id, ct)).Select(ConstanciasComun.Dto).ToList());
        });

        g.MapGet("/{cid:long}/pdf", async (long id, long cid, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IAlcancePoblacion alcance, IConstanciaRepositorio repo, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            if (await repo.ObtenerAsync(inst, cid, ct) is not { } c || c.PersonaId != id) return Results.NotFound();
            return await ConstanciasComun.Pdf(c, almacen, ct);
        });

        g.MapPost("/{cid:long}/anular", async (long id, long cid, ConstanciasComun.AnularPeticion a, HttpContext http,
            ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, IAlcancePoblacion alcance,
            IConstanciaRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            if (await repo.ObtenerAsync(inst, cid, ct) is not { } c || c.PersonaId != id) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(a.Motivo))
                return Results.UnprocessableEntity(new { error = "El motivo de la anulaci\u00f3n es obligatorio." });
            if (c.Estado == EstadoConstancia.Anulada)
                return Results.Conflict(new { error = "La constancia ya est\u00e1 anulada." });
            await repo.AnularAsync(c, actor.Id, a.Motivo.Trim(), ct);
            return Results.Ok(ConstanciasComun.Dto(c));
        });
    }

    private static async Task<Usuario?> ActorConPermiso(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != ctx.InstitucionId) return null;
        return http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "constancias", "emitir") ? actor : null;
    }
}
