using Gente360.Api.Seguridad;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Fotografia de la persona, guardada como Documento (tipo documental "foto-persona", confidencialidad normal).
/// Subir = personas.editar; leer = personas.ver + alcance de poblacion; /me/foto = la propia (enlace usuario-persona).
/// </summary>
public static class FotoPersonaEndpoints
{
    private const long TamanoMaximo = 5 * 1024 * 1024;
    private static readonly Dictionary<string, string> Tipos = new(StringComparer.OrdinalIgnoreCase)
        { [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg" };

    public static void MapFotoPersona(this IEndpointRouteBuilder app)
    {
        app.MapGet("/personas/{id:long}/foto", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, Gente360DbContext db, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "ver", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct))
                return Results.NotFound();
            return await Entregar(db, almacen, inst, id, ct);
        }).RequireAuthorization();

        app.MapPost("/personas/{id:long}/foto", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IDocumentoRepositorio repo, Gente360DbContext db, IAlmacenObjetos almacen,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "editar", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is not { } objetivo || !await AlcanceHelper.PersonaVisibleAsync(http, inst, objetivo, ct))
                return Results.NotFound();
            if (!http.Request.HasFormContentType) return Invalido("archivo", "La solicitud debe ser multipart/form-data.");
            if (http.Request.ContentLength > TamanoMaximo + 1024 * 1024) return Excedido();
            var limite = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (limite is { IsReadOnly: false }) limite.MaxRequestBodySize = TamanoMaximo + 1024 * 1024;
            IFormCollection form;
            try { form = await http.Request.ReadFormAsync(ct); }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { return Excedido(); }
            catch (InvalidDataException) { return Excedido(); }

            var archivo = form.Files.GetFile("archivo");
            if (archivo is null || archivo.Length == 0) return Invalido("archivo", "El archivo es obligatorio y no puede estar vac\u00edo.");
            if (archivo.Length > TamanoMaximo) return Excedido();
            var nombre = Path.GetFileName(archivo.FileName);
            if (string.IsNullOrWhiteSpace(nombre) || !Tipos.ContainsKey(Path.GetExtension(nombre)))
                return Invalido("archivo", "La foto debe ser png, jpg o jpeg.");

            var tipoId = await TiposDocumentalesPersona.AsegurarAsync(db, inst, ct);
            string huella, referencia;
            await using (var s = archivo.OpenReadStream())
            {
                huella = await CalculadoraHuella.Sha256Async(s, ct);
                s.Position = 0;
                referencia = await almacen.GuardarAsync(s, nombre, ct);
            }
            var doc = new Documento
            {
                PersonaId = id, TipoDocumentalId = tipoId, Nombre = nombre, HuellaSha256 = huella,
                ReferenciaObjeto = referencia, TamanoBytes = archivo.Length, Confidencialidad = NivelConfidencialidad.Normal,
            };
            return await repo.AgregarAsync(inst, usuario.UsuarioId, doc, ct) == ResultadoDocumento.Creado
                ? Results.Json(DocumentosEndpoints.Dto(doc), statusCode: StatusCodes.Status201Created)
                : Results.NotFound();
        }).RequireAuthorization().DisableAntiforgery();

        app.MapGet("/me/foto", async (HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db,
            IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } personaId)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            return await Entregar(db, almacen, inst, personaId, ct);
        }).RequireAuthorization();
    }

    private static async Task<IResult> Entregar(Gente360DbContext db, IAlmacenObjetos almacen, long inst, long personaId, CancellationToken ct)
    {
        if (await TiposDocumentalesPersona.UltimaFotoAsync(db, inst, personaId, ct) is not { } doc) return Results.NotFound();
        Stream contenido;
        try { contenido = await almacen.AbrirAsync(doc.ReferenciaObjeto, ct); }
        catch (FileNotFoundException) { return Results.NotFound(); }
        var tipo = Tipos.GetValueOrDefault(Path.GetExtension(doc.Nombre), "application/octet-stream");
        return Results.File(contenido, tipo);
    }

    private static async Task<bool> Puede(HttpContext http, ContextoInstitucionPeticion ctx, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return false;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "personas", accion);
    }

    private static IResult Excedido() =>
        Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "La foto excede el tama\u00f1o m\u00e1ximo permitido.",
            detail: $"M\u00e1ximo {TamanoMaximo} bytes.");

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
