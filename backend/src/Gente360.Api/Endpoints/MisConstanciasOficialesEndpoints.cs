using Gente360.Infraestructura.Persistencia;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Documentos;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de constancias OFICIALES (firmadas por RH con RUBRICA): el funcionario solicita, consulta las suyas y
/// descarga el PDF firmado cuando exista. Sin permiso extra: la autoridad es el enlace usuario-persona
/// (Usuario.PersonaId). Una solicitud ajena no revela su existencia (404).
/// </summary>
public static class MisConstanciasOficialesEndpoints
{
    public static void MapMisConstanciasOficiales(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/constancias/oficiales").RequireAuthorization();

        g.MapPost("/", async (ConstanciasOficialesComun.CrearPeticion a, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudConstanciaOficialRepositorio repo, TimeProvider reloj, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var s = new SolicitudConstanciaOficial
            {
                InstitucionId = p.Inst,
                PersonaId = p.PersonaId,
                Tipo = a.Tipo,
                SolicitadaPor = p.ActorId,
                FechaSolicitud = reloj.GetUtcNow(),
            };
            try { await repo.CrearSolicitadaAsync(s, p.ActorId, ct); }
            catch (ConstanciaOficialDuplicadaException)
            {
                return Results.Conflict(new { error = "Ya ten\u00e9s una solicitud pendiente de ese tipo de constancia." });
            }
            return Results.Ok(ConstanciasOficialesComun.Dto(s));
        });

        g.MapGet("/", async (HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudConstanciaOficialRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok((await repo.MisAsync(p.Inst, p.PersonaId, ct)).Select(ConstanciasOficialesComun.Dto).ToList());
        });

        g.MapGet("/{id:long}/pdf", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudConstanciaOficialRepositorio repo, IDocumentoRepositorio documentos, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (await repo.ObtenerAsync(p.Inst, id, ct) is not { } s || s.PersonaId != p.PersonaId) return Results.NotFound();
            if (s.DocumentoFirmadoId is not { } docId) return Results.NotFound();
            if (await documentos.ObtenerAsync(p.Inst, docId, ct) is not { } doc) return Results.NotFound();
            Stream contenido;
            try { contenido = await almacen.AbrirAsync(doc.ReferenciaObjeto, ct); }
            catch (FileNotFoundException) { return Results.NotFound(); }
            return Results.File(contenido, "application/pdf", fileDownloadName: doc.Nombre);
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
