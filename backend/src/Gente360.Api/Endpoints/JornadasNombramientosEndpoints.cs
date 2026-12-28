using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Jornada catalogada de los nombramientos (Inc 27.1). El nombramiento nacio con la jornada como texto; carrera profesional (y planillas) necesitan la
/// del catalogo con su proporcion confirmada. Aqui se listan los nombramientos no vencidos SIN jornada, agrupados por ese texto, y una persona asigna la
/// jornada a cada grupo. Nunca se asigna sola ni se sobrescribe una ya asignada. Requiere personas.editar y respeta el alcance por poblacion.
/// </summary>
public static class JornadasNombramientosEndpoints
{
    public sealed record JornadaOpcionDto(long Id, string Codigo, string Nombre, decimal? Proporcion);
    public sealed record GrupoSinJornadaDto(string Texto, int Nombramientos, int Plazas);
    public sealed record AsignarJornadaDto(string? Texto, long? JornadaId);
    public sealed record AsignadaDto(int Nombramientos, int Plazas);

    public static void MapJornadasNombramientos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/nombramientos").RequireAuthorization();

        g.MapGet("/jornadas", async (HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db, CancellationToken ct) =>
        {
            if (await Editor(http, ctx, ct) is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            return Results.Ok(await db.Jornadas.AsNoTracking().Where(j => j.InstitucionId == inst && j.Activo).OrderBy(j => j.Nombre)
                .Select(j => new JornadaOpcionDto(j.Id, j.Codigo, j.Nombre, j.Proporcion)).ToListAsync(ct));
        });

        g.MapGet("/sin-jornada", async (HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, IReloj reloj, Gente360DbContext db, CancellationToken ct) =>
        {
            if (await Editor(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            var visible = await alcance.ResolverAsync(actor, inst, ct);
            var nombramientos = await Pendientes(db, inst, reloj.HoyCR(), visible).GroupBy(n => n.Jornada).Select(x => new { Texto = x.Key, Total = x.Count() }).ToListAsync(ct);
            var plazas = PuedePlazas(http, actor)
                ? await db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst && p.JornadaId == null).GroupBy(p => p.Jornada).Select(x => new { Texto = x.Key, Total = x.Count() }).ToListAsync(ct)
                : [];
            return Results.Ok(nombramientos.Select(x => x.Texto).Union(plazas.Select(x => x.Texto)).Order(StringComparer.CurrentCultureIgnoreCase)
                .Select(t => new GrupoSinJornadaDto(t, nombramientos.FirstOrDefault(x => x.Texto == t)?.Total ?? 0, plazas.FirstOrDefault(x => x.Texto == t)?.Total ?? 0)).ToList());
        });

        g.MapPost("/asignar-jornada", async (AsignarJornadaDto a, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, IReloj reloj,
            Gente360DbContext db, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (await Editor(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (string.IsNullOrWhiteSpace(a.Texto)) return CatalogosEndpoints.Invalido("texto", "Indique el grupo de nombramientos.");
            var jornada = a.JornadaId is { } jid ? await db.Jornadas.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jid && j.InstitucionId == inst && j.Activo, ct) : null;
            if (jornada is null) return CatalogosEndpoints.Invalido("jornadaId", "La jornada no existe en el cat\u00e1logo de esta instituci\u00f3n o est\u00e1 inactiva.");
            if (jornada.Proporcion is null)
                return Results.Conflict(new { error = "La jornada no tiene su proporci\u00f3n confirmada: ind\u00edquela primero en Jornadas y sitios." });

            var visible = await alcance.ResolverAsync(actor, inst, ct);
            var hoy = reloj.HoyCR();
            var ids = await Pendientes(db, inst, hoy, visible).Where(n => n.Jornada == a.Texto).Select(n => n.Id).ToListAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var n1 = await db.Nombramientos.Where(n => n.InstitucionId == inst && ids.Contains(n.Id) && n.JornadaId == null)
                .ExecuteUpdateAsync(u => u.SetProperty(n => n.JornadaId, (long?)jornada.Id), ct);
            var n2 = PuedePlazas(http, actor)
                ? await db.Plazas.Where(p => p.InstitucionId == inst && p.Jornada == a.Texto && p.JornadaId == null).ExecuteUpdateAsync(u => u.SetProperty(p => p.JornadaId, (long?)jornada.Id), ct)
                : 0;
            await tx.CommitAsync(ct);
            await bitacora.Registrar("nombramientos_jornada_asignada", "jornada", jornada.Id.ToString(), null,
                JsonSerializer.Serialize(new { texto = a.Texto, nombramientos = n1, plazas = n2 }), ct);
            return Results.Ok(new AsignadaDto(n1, n2));
        });
    }

    /// <summary>Nombramientos vigentes o futuros sin jornada catalogada, de personas dentro del alcance del actor.</summary>
    private static IQueryable<Dominio.Expediente.Nombramiento> Pendientes(Gente360DbContext db, long inst, DateOnly hoy, AlcanceVisible visible)
    {
        var q = db.Nombramientos.AsNoTracking().Where(n => n.InstitucionId == inst && n.JornadaId == null && (n.VigenciaHasta == null || n.VigenciaHasta > hoy));
        if (visible.EsTotal) return q;
        var unidades = visible.UnidadIds!.ToList();
        return q.Where(n => db.Personas.Any(p => p.Id == n.PersonaId && p.InstitucionId == inst && p.UnidadId != null && unidades.Contains(p.UnidadId.Value)));
    }

    private static bool PuedePlazas(HttpContext http, Usuario actor) =>
        http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, PlazasEndpoints.Recurso, "gestionar");

    private static async Task<Usuario?> Editor(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null } && actor.InstitucionId == inst
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, NombramientosEndpoints.Recurso, "editar") ? actor : null;
    }
}
