using Gente360.Infraestructura.Persistencia;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Documentos;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de constancias: el funcionario emite y descarga las suyas. Sin permiso extra: la autoridad es el
/// enlace usuario-persona (Usuario.PersonaId). Una constancia ajena no revela su existencia (404).
/// </summary>
public static class MisConstanciasEndpoints
{
    public static void MapMisConstancias(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/constancias").RequireAuthorization();

        g.MapPost("/", async (ConstanciasComun.EmitirPeticion a, HttpContext http, ContextoInstitucionPeticion ctx,
            IServicioConstancias servicio, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return ConstanciasComun.Resultado(await servicio.EmitirAsync(p.Inst, p.PersonaId, a.Tipo, p.ActorId, ct));
        });

        g.MapGet("/", async (HttpContext http, ContextoInstitucionPeticion ctx, IConstanciaRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok((await repo.ListarDePersonaAsync(p.Inst, p.PersonaId, ct)).Select(ConstanciasComun.Dto).ToList());
        });

        g.MapGet("/{id:long}/pdf", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IConstanciaRepositorio repo, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (await repo.ObtenerAsync(p.Inst, id, ct) is not { } c || c.PersonaId != p.PersonaId) return Results.NotFound();
            return await ConstanciasComun.Pdf(c, almacen, ct);
        });
    }

    private readonly record struct Contexto(long Inst, long PersonaId, long ActorId, IResult? Error);

    /// <summary>Resuelve institucion y persona ligada del actor. Error: 403 sin institucion/actor; 409 sin persona ligada.</summary>
    private static async Task<Contexto> Propia(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Err(Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Err(Results.StatusCode(StatusCodes.Status403Forbidden));
        if (actor.PersonaId is not { } personaId)
            return Err(Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." }));
        return new Contexto(inst, personaId, actor.Id, null);
    }

    private static Contexto Err(IResult r) => new(0, 0, 0, r);
}
