using Gente360.Api.Seguridad;
using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

public static class OrganigramaEndpoints
{
    public const string Recurso = "organigrama";
    public const string AccionGestionar = "gestionar";

    public sealed record TipoUnidadAlta(string? Codigo, string? Nombre, int? NivelDefault, int? Orden, bool? Activo);
    public sealed record TipoUnidadDto(long Id, string Codigo, string Nombre, int NivelDefault, int Orden, bool Activo);

    public static void MapOrganigrama(this IEndpointRouteBuilder app)
    {
        // Lectura: cualquier usuario autenticado. Escritura: organigrama.gestionar dentro de una institucion.
        var g = app.MapGroup("/organigrama").RequireAuthorization().RequierePermisoEscritura(Recurso, AccionGestionar);
        MapTiposUnidad(g.MapGroup("/tipos-unidad"));
    }

    private static void MapTiposUnidad(RouteGroupBuilder g)
    {
        g.MapGet("/", async (ITipoUnidadRepositorio repo, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
            ctx.InstitucionId is { } inst
                ? Results.Ok((await repo.ListarAsync(inst, ct)).Select(Dto))
                : Results.Ok(Array.Empty<TipoUnidadDto>()));

        g.MapPost("/", async (TipoUnidadAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            if (Validar(a) is { } err) return err;
            var t = new TipoUnidad
            {
                InstitucionId = ctx.InstitucionId!.Value, Codigo = a.Codigo!.Trim(), Nombre = a.Nombre!.Trim(),
                NivelDefault = a.NivelDefault ?? 0, Orden = a.Orden ?? 0, Activo = a.Activo ?? true,
            };
            db.TiposUnidad.Add(t);
            return await Guardar(db, ct, () => Results.Created($"/organigrama/tipos-unidad/{t.Id}", Dto(t)));
        });

        g.MapPut("/{id:long}", async (long id, TipoUnidadAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            if (Validar(a) is { } err) return err;
            var t = await db.TiposUnidad.FirstOrDefaultAsync(x => x.InstitucionId == ctx.InstitucionId!.Value && x.Id == id, ct);
            if (t is null) return Results.NotFound();
            t.Codigo = a.Codigo!.Trim(); t.Nombre = a.Nombre!.Trim();
            t.NivelDefault = a.NivelDefault ?? t.NivelDefault; t.Orden = a.Orden ?? t.Orden; t.Activo = a.Activo ?? t.Activo;
            return await Guardar(db, ct, () => Results.Ok(Dto(t)));
        });

        // Baja logica: las unidades referencian el tipo.
        g.MapDelete("/{id:long}", async (long id, Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            var t = await db.TiposUnidad.FirstOrDefaultAsync(x => x.InstitucionId == ctx.InstitucionId!.Value && x.Id == id, ct);
            if (t is null) return Results.NotFound();
            t.Activo = false;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static TipoUnidadDto Dto(TipoUnidad t) => new(t.Id, t.Codigo, t.Nombre, t.NivelDefault, t.Orden, t.Activo);

    private static IResult? Validar(TipoUnidadAlta a)
    {
        if (CatalogosEndpoints.Validar(a.Codigo, a.Nombre) is { } err) return err;
        if (a.NivelDefault is < 0 or > 20)
            return CatalogosEndpoints.Invalido("nivelDefault", "El nivel debe estar entre 0 y 20.");
        return null;
    }

    private static async Task<IResult> Guardar(Gente360DbContext db, CancellationToken ct, Func<IResult> ok)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return ok();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { error = "Ya existe un tipo de unidad con ese c\u00f3digo." });
        }
    }
}
