using Gente360.Api.Seguridad;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Catalogo de grados academicos del Manual de Puestos (RQ 08-02), editable por institucion.
/// Lectura: cualquier usuario autenticado. Escritura: permiso catalogos.editar.
/// </summary>
public static class CatalogoGradoAcademicoEndpoints
{
    public sealed record GradoAlta(string? Nombre, string? TipoCategoria, bool? Activo);
    public sealed record GradoDto(long Id, string Nombre, string TipoCategoria, bool Activo);

    public static void MapCatalogoGradosAcademicos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/manual-puestos/catalogo-grados").RequireAuthorization()
            .RequierePermisoEscritura(CatalogosEndpoints.Recurso, CatalogosEndpoints.Accion);

        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok((await db.CatalogoGradosAcademicos.AsNoTracking().OrderBy(x => x.Nombre).ToListAsync(ct)).Select(Dto)));

        g.MapGet("/{id:long}", async (long id, Gente360DbContext db, CancellationToken ct) =>
            await db.CatalogoGradosAcademicos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } x
                ? Results.Ok(Dto(x)) : Results.NotFound());

        g.MapPost("/", async (GradoAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (Validar(a, out var tipo) is { } err) return err;
            var x = new CatalogoGradoAcademico
            { InstitucionId = ctx.InstitucionId!.Value, Nombre = a.Nombre!.Trim(), TipoCategoria = tipo, Activo = a.Activo ?? true };
            db.CatalogoGradosAcademicos.Add(x);
            var res = await Guardar(db, ct, () => Results.Created($"/manual-puestos/catalogo-grados/{x.Id}", Dto(x)));
            if (x.Id > 0) await bitacora.Registrar("catalogo_grado_academico_alta", "catalogo_grado_academico", x.Id.ToString(), null, ct);
            return res;
        });

        g.MapPut("/{id:long}", async (long id, GradoAlta a, Gente360DbContext db,
            IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (Validar(a, out var tipo) is { } err) return err;
            var x = await db.CatalogoGradosAcademicos.FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            var anterior = $"{x.Nombre}|{x.TipoCategoria}|{x.Activo}";
            x.Nombre = a.Nombre!.Trim(); x.TipoCategoria = tipo; x.Activo = a.Activo ?? x.Activo;
            var res = await Guardar(db, ct, () => Results.Ok(Dto(x)));
            if (res is not IStatusCodeHttpResult { StatusCode: >= 400 })
                await bitacora.Registrar("catalogo_grado_academico_editado", "catalogo_grado_academico", id.ToString(), anterior, ct);
            return res;
        });

        g.MapDelete("/{id:long}", async (long id, Gente360DbContext db, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var x = await db.CatalogoGradosAcademicos.FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            x.Activo = false;
            await db.SaveChangesAsync(ct);
            await bitacora.Registrar("catalogo_grado_academico_desactivado", "catalogo_grado_academico", id.ToString(), null, ct);
            return Results.NoContent();
        });
    }

    private static GradoDto Dto(CatalogoGradoAcademico x) => new(x.Id, x.Nombre, x.TipoCategoria.ToString(), x.Activo);

    /// <summary>Parsea un enum recibido como texto; rechaza vacio, numericos y no definidos.</summary>
    private static bool TryEnum<T>(string? valor, out T resultado) where T : struct, Enum
    {
        resultado = default;
        if (string.IsNullOrWhiteSpace(valor)) return false;
        var v = valor.Trim();
        if (long.TryParse(v, out _)) return false;
        return Enum.TryParse(v, true, out resultado) && Enum.IsDefined(resultado);
    }

    private static IResult? Validar(GradoAlta a, out TipoCategoriaGrado tipo)
    {
        tipo = default;
        if (string.IsNullOrWhiteSpace(a.Nombre) || a.Nombre.Trim().Length > 200)
            return CatalogosEndpoints.Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).");
        if (!TryEnum(a.TipoCategoria, out tipo))
            return CatalogosEndpoints.Invalido("tipoCategoria", "El tipo de categor\u00eda no es v\u00e1lido (Profesional, NoProfesional).");
        return null;
    }

    private static async Task<IResult> Guardar(Gente360DbContext db, CancellationToken ct, Func<IResult> ok)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return ok();
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { error = "Ya existe un grado acad\u00e9mico con ese nombre." });
        }
    }
}
