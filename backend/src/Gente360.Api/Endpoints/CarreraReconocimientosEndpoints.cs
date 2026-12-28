using Microsoft.EntityFrameworkCore;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Reconocimientos de Carrera Profesional (Inc 27). Requiere carrera.gestionar.
/// POST /carrera/reconocimientos/{id}/marcar-sin-vencimiento: marca pre-Ley 9635 con resolucion + documento de continuidad.
/// 200 { estado: Marcado | EnRevision }; 404 inexistente; 409 no vigente o posterior al corte; 422 falta resolucion o continuidad.
/// </summary>
public static class CarreraReconocimientosEndpoints
{
    public sealed record MarcaSinVencimientoAlta(string? NormaSustento, long? DocumentoSustentoId);

    public static void MapCarreraReconocimientos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/carrera/reconocimientos").RequireAuthorization().RequierePermiso(CarreraConfiguracionEndpoints.Recurso, "gestionar");

        g.MapPost("/{id:long}/marcar-sin-vencimiento", async (long id, MarcaSinVencimientoAlta a, ContextoInstitucionPeticion ctx, IReloj reloj,
            HttpContext http, IAlcancePoblacion alcance, MarcadorSinVencimientoCarrera marcador, Gente360DbContext db, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var previo = await db.Reconocimientos.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.PersonaId, x.SinVencimiento, x.SinVencimientoEnRevision }).FirstOrDefaultAsync(ct);
            if (previo is null) return Results.NotFound();
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var visible = await alcance.ResolverAsync(actor, inst, ct);
            if (!visible.EsTotal && !visible.Permite(await db.Personas.AsNoTracking().Where(p => p.Id == previo.PersonaId && p.InstitucionId == inst).Select(p => p.UnidadId).FirstOrDefaultAsync(ct)))
                return Results.NotFound(); // fuera de alcance: no revela existencia
            // El sustento debe ser un documento del expediente de la misma persona, no un numero cualquiera.
            if (a.DocumentoSustentoId is > 0 && !await db.Documentos.AsNoTracking().AnyAsync(x => x.Id == a.DocumentoSustentoId && x.InstitucionId == inst && x.PersonaId == previo.PersonaId, ct))
                return Results.UnprocessableEntity(new { error = "El documento de continuidad no est\u00e1 en el expediente de la persona.", campo = "documentoSustentoId" });
            var r = await marcador.MarcarAsync(inst, id, a.NormaSustento, a.DocumentoSustentoId, reloj.HoyCR(), ct);
            switch (r.Resultado)
            {
                case ResultadoMarcaSinVencimiento.NoEncontrado: return Results.NotFound();
                case ResultadoMarcaSinVencimiento.NoVigente:
                    return Results.Conflict(new { error = "Solo se puede marcar un reconocimiento vigente." });
                case ResultadoMarcaSinVencimiento.PosteriorAlCorte:
                    return Results.Conflict(new { error = $"Solo los puntos reconocidos antes del {r.FechaCorte:yyyy-MM-dd} (Ley 9635) pueden quedar sin vencimiento." });
                case ResultadoMarcaSinVencimiento.FaltaResolucion:
                    return Results.UnprocessableEntity(new { error = "La resolucion que sustenta la marca es obligatoria.", campo = "normaSustento" });
                case ResultadoMarcaSinVencimiento.FaltaContinuidad:
                    return Results.UnprocessableEntity(new { error = "El documento de continuidad de la relaci\u00f3n de empleo es obligatorio.", campo = "documentoSustentoId" });
            }
            string? despues = r.Resultado switch
            {
                ResultadoMarcaSinVencimiento.Marcado => Estado(true, false),
                ResultadoMarcaSinVencimiento.EnRevision => Estado(false, true),
                _ => null,
            };
            if (despues is not null)
                await bitacora.Registrar("carrera_sin_vencimiento_" + r.Resultado.ToString().ToLowerInvariant(), "reconocimiento_carrera", id.ToString(),
                    Estado(previo.SinVencimiento, previo.SinVencimientoEnRevision), despues, ct);
            return Results.Ok(new { estado = r.Resultado.ToString() });
        });
    }

    private static string Estado(bool sinVencimiento, bool enRevision) =>
        $"sinVencimiento={sinVencimiento.ToString().ToLowerInvariant()};enRevision={enRevision.ToString().ToLowerInvariant()}";
}
