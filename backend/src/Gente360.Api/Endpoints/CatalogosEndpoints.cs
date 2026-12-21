using Gente360.Api.Seguridad;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Clasificacion;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

public static class CatalogosEndpoints
{
    public const string Recurso = "catalogos";
    public const string Accion = "editar";

    public sealed record UnidadAlta(string? Codigo, string? Nombre, long? PadreId, long? JefaturaPersonaId, bool? Activo,
        long? TipoUnidadId = null, int? NivelJerarquico = null);
    public sealed record UnidadDto(long Id, string Codigo, string Nombre, long? PadreId, long? JefaturaPersonaId, bool Activo,
        long? TipoUnidadId = null, int NivelJerarquico = 0);
    public sealed record SimpleAlta(string? Codigo, string? Nombre, bool? Activo);
    public sealed record SimpleDto(long Id, string Codigo, string Nombre, bool Activo);

    public static void MapCatalogos(this IEndpointRouteBuilder app)
    {
        // Lectura: cualquier usuario autenticado. Escritura: permiso catalogos.editar dentro de una institucion.
        var g = app.MapGroup("/catalogos").RequireAuthorization().RequierePermisoEscritura(Recurso, Accion);

        MapUnidades(g.MapGroup("/unidades"));
        MapImportar(g);
        ClasificacionEndpoints.MapClasificacion(g);
        MapSimple<TipoDocumental>(g.MapGroup("/tipos-documentales"), "/catalogos/tipos-documentales");

        // Catalogos GLOBALES: solo lectura (la BD ni siquiera concede escritura al rol de la app).
        g.MapGet("/paises", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok(await db.Paises.AsNoTracking().OrderBy(x => x.Nombre)
                .Select(x => new { x.Id, x.Codigo, x.Nombre }).ToListAsync(ct)));
        g.MapGet("/niveles-academicos", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok(await db.NivelesAcademicos.AsNoTracking().OrderBy(x => x.Orden)
                .Select(x => new { x.Id, x.Nombre, x.Orden }).ToListAsync(ct)));
        g.MapGet("/instituciones-educativas", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok(await db.InstitucionesEducativas.AsNoTracking().OrderBy(x => x.Nombre)
                .Select(x => new { x.Id, x.Nombre, x.PaisCodigo }).ToListAsync(ct)));
    }

    private const long ImportarMaximoBytes = 5 * 1024 * 1024;

    /// <summary>POST /catalogos/importar: CSV multipart (campo "archivo") de la Relacion de Puestos; ver ImportadorRelacionPuestos para las columnas.</summary>
    private static void MapImportar(RouteGroupBuilder g)
    {
        // API con JWT en cabecera (sin cookies): no aplica antiforgery de formularios.
        g.MapPost("/importar", async (HttpContext http, ContextoInstitucionPeticion ctx, IConfiguration config,
            IContextoUsuario usuario, IReloj reloj, IBitacoraServicio bitacora, ImportadorRelacionPuestos importador, CancellationToken ct) =>
        {
            if (!http.Request.HasFormContentType) return Invalido("archivo", "La solicitud debe ser multipart/form-data.");
            var maximo = config.GetValue("Catalogos:ImportarMaximoBytes", ImportarMaximoBytes);
            var tope = maximo + 1024 * 1024;
            if (http.Request.ContentLength > tope) return TamanoExcedido(maximo);
            var limite = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (limite is { IsReadOnly: false }) limite.MaxRequestBodySize = tope;
            IFormCollection form;
            try { form = await http.Request.ReadFormAsync(ct); }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { return TamanoExcedido(maximo); }
            catch (InvalidDataException) { return TamanoExcedido(maximo); }
            var archivo = form.Files.GetFile("archivo");
            if (archivo is null || archivo.Length == 0) return Invalido("archivo", "El archivo es obligatorio y no puede estar vac\u00edo.");
            if (archivo.Length > maximo) return TamanoExcedido(maximo);
            string texto;
            using (var lector = new StreamReader(archivo.OpenReadStream(), System.Text.Encoding.UTF8, true))
                texto = await lector.ReadToEndAsync(ct);
            var r = await importador.ImportarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, texto, reloj.HoyCR(), ct);
            await bitacora.Registrar("relacion_puestos_importada", "relacion_puestos", null,
                $"creados={r.Creados};actualizados={r.Actualizados};errores={r.Errores.Count}", ct);
            return Results.Ok(new
            {
                creados = r.Creados, actualizados = r.Actualizados, omitidos = r.Omitidos,
                errores = r.Errores.Select(e => new { fila = e.Fila, mensaje = e.Mensaje }),
            });
        }).DisableAntiforgery();
    }

    private static IResult TamanoExcedido(long maximo) =>
        Results.Json(new { error = $"El archivo excede el tama\u00f1o m\u00e1ximo de {maximo / (1024 * 1024)} MB." },
            statusCode: StatusCodes.Status413PayloadTooLarge);

    private static void MapUnidades(RouteGroupBuilder g)
    {
        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok((await db.Unidades.AsNoTracking().OrderBy(u => u.Codigo).ToListAsync(ct)).Select(Dto)));

        g.MapGet("/{id:long}", async (long id, Gente360DbContext db, CancellationToken ct) =>
            await db.Unidades.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct) is { } u
                ? Results.Ok(Dto(u)) : Results.NotFound());

        g.MapGet("/{id:long}/descendientes", async (long id, ICatalogoRepositorio repo, CancellationToken ct) =>
            await repo.DescendientesAsync(id, ct) is { } d
                ? Results.Ok(d.OrderBy(x => x.Codigo).Select(Dto))
                : Results.NotFound());

        g.MapPost("/", async (UnidadAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            ICatalogoRepositorio repo, CancellationToken ct) =>
        {
            if (Validar(a.Codigo, a.Nombre) is { } err) return err;
            if (await repo.ValidarPadreAsync(null, a.PadreId, ct) is { } e2) return Invalido("padreId", e2);
            if (await ValidarTipoAsync(db, ctx.InstitucionId!.Value, a, ct) is { } e3) return e3;
            var u = new Unidad
            {
                InstitucionId = ctx.InstitucionId!.Value, Codigo = a.Codigo!.Trim(), Nombre = a.Nombre!.Trim(),
                PadreId = a.PadreId, JefaturaPersonaId = a.JefaturaPersonaId, Activo = a.Activo ?? true,
                TipoUnidadId = a.TipoUnidadId, NivelJerarquico = a.NivelJerarquico ?? 0,
            };
            db.Unidades.Add(u);
            return await Guardar(db, ct, () => Results.Created($"/catalogos/unidades/{u.Id}", Dto(u)));
        });

        g.MapPut("/{id:long}", async (long id, UnidadAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx,
            ICatalogoRepositorio repo, CancellationToken ct) =>
        {
            if (Validar(a.Codigo, a.Nombre) is { } err) return err;
            var u = await db.Unidades.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (u is null) return Results.NotFound();
            if (await repo.ValidarPadreAsync(id, a.PadreId, ct) is { } e2) return Invalido("padreId", e2);
            if (await ValidarTipoAsync(db, u.InstitucionId, a, ct) is { } e3) return e3;
            if (a.Activo == false && u.Activo && await TieneHijosActivos(db, id, ct))
                return Results.Conflict(new { error = "No se puede desactivar una unidad con unidades hijas activas." });
            u.Codigo = a.Codigo!.Trim(); u.Nombre = a.Nombre!.Trim();
            // La jefatura NO se toca aqui: se gestiona solo por /organigrama/unidades/{id}/jefaturas.
            u.PadreId = a.PadreId; u.Activo = a.Activo ?? u.Activo;
            u.TipoUnidadId = a.TipoUnidadId;
            u.NivelJerarquico = a.NivelJerarquico ?? 0; // PUT reemplaza (null = 0)
            return await Guardar(db, ct, () => Results.Ok(Dto(u)));
        });

        // Baja logica: el catalogo se referencia desde datos historicos.
        g.MapDelete("/{id:long}", async (long id, Gente360DbContext db, CancellationToken ct) =>
        {
            var u = await db.Unidades.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (u is null) return Results.NotFound();
            if (await TieneHijosActivos(db, id, ct))
                return Results.Conflict(new { error = "No se puede desactivar una unidad con unidades hijas activas." });
            u.Activo = false;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>El tipo, si viene, debe existir y estar activo en la institucion (null se permite: hueco SinTipo). Nivel no negativo.</summary>
    private static async Task<IResult?> ValidarTipoAsync(Gente360DbContext db, long institucionId, UnidadAlta a, CancellationToken ct)
    {
        if (a.NivelJerarquico is < 0 or > 50) return Invalido("nivelJerarquico", "El nivel jer\u00e1rquico debe estar entre 0 y 50.");
        if (a.TipoUnidadId is { } t && !await db.TiposUnidad.AsNoTracking().AnyAsync(x => x.Id == t && x.InstitucionId == institucionId && x.Activo, ct))
            return Invalido("tipoUnidadId", "El tipo de unidad no es v\u00e1lido para esta instituci\u00f3n.");
        return null;
    }

    private static Task<bool> TieneHijosActivos(Gente360DbContext db, long id, CancellationToken ct) =>
        db.Unidades.AnyAsync(h => h.PadreId == id && h.Activo, ct);

    private static void MapSimple<T>(RouteGroupBuilder g, string ruta) where T : class, ICatalogoSimple, new()
    {
        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok((await db.Set<T>().AsNoTracking().OrderBy(x => x.Codigo).ToListAsync(ct)).Select(Dto)));

        g.MapGet("/{id:long}", async (long id, Gente360DbContext db, CancellationToken ct) =>
            await db.Set<T>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } x
                ? Results.Ok(Dto(x)) : Results.NotFound());

        g.MapPost("/", async (SimpleAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            if (Validar(a.Codigo, a.Nombre) is { } err) return err;
            var x = new T
            {
                InstitucionId = ctx.InstitucionId!.Value, Codigo = a.Codigo!.Trim(),
                Nombre = a.Nombre!.Trim(), Activo = a.Activo ?? true,
            };
            db.Set<T>().Add(x);
            return await Guardar(db, ct, () => Results.Created($"{ruta}/{x.Id}", Dto(x)));
        });

        g.MapPut("/{id:long}", async (long id, SimpleAlta a, Gente360DbContext db, CancellationToken ct) =>
        {
            if (Validar(a.Codigo, a.Nombre) is { } err) return err;
            var x = await db.Set<T>().FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            x.Codigo = a.Codigo!.Trim(); x.Nombre = a.Nombre!.Trim(); x.Activo = a.Activo ?? x.Activo;
            return await Guardar(db, ct, () => Results.Ok(Dto(x)));
        });

        g.MapDelete("/{id:long}", async (long id, Gente360DbContext db, CancellationToken ct) =>
        {
            var x = await db.Set<T>().FirstOrDefaultAsync(y => y.Id == id, ct);
            if (x is null) return Results.NotFound();
            x.Activo = false;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static UnidadDto Dto(Unidad u) => new(u.Id, u.Codigo, u.Nombre, u.PadreId, u.JefaturaPersonaId, u.Activo, u.TipoUnidadId, u.NivelJerarquico);
    private static SimpleDto Dto(ICatalogoSimple x) => new(x.Id, x.Codigo, x.Nombre, x.Activo);

    internal static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    internal static IResult? Validar(string? codigo, string? nombre)
    {
        if (string.IsNullOrWhiteSpace(codigo) || codigo.Trim().Length > 50)
            return Invalido("codigo", "El c\u00f3digo es obligatorio (m\u00e1ximo 50 caracteres).");
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Trim().Length > 200)
            return Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).");
        return null;
    }

    internal static async Task<IResult> Guardar(Gente360DbContext db, CancellationToken ct, Func<IResult> ok)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return ok();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { error = "Ya existe un registro con ese c\u00f3digo." });
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return Invalido("padreId", "La unidad padre no es v\u00e1lida para esta instituci\u00f3n.");
        }
    }
}
