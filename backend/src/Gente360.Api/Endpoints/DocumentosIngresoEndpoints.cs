using System.Globalization;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Documentos de ingreso de la persona (hoja de delincuencia, dictamen, etc.) con checklist derivado (no persistido).
/// Ver = expediente.ver; registrar/anular = expediente.editar; /me = solo lectura de los propios (enlace usuario-persona).
/// </summary>
public static class DocumentosIngresoEndpoints
{
    public const string Recurso = "expediente";
    private const long TamanoMaximo = 10 * 1024 * 1024;
    private const long SobrecargaMultipart = 1024 * 1024;

    public sealed record DocumentoIngresoDto(long Id, string Tipo, DateOnly FechaEmision, DateOnly? FechaVencimiento, bool Vencido,
        long? DocumentoId, string? Observacion, string Estado, DateTimeOffset FechaRegistro, string? MotivoAnulacion, DateTimeOffset? FechaAnulacion);

    public sealed record ChecklistDto(string Tipo, string Estado);

    public sealed record AnulacionDto(string? Motivo);

    public static DocumentoIngresoDto Dto(DocumentoIngreso d, DateOnly hoy) => new(d.Id, d.Tipo, d.FechaEmision, d.FechaVencimiento,
        d.Estado == EstadoDocumentoIngreso.Registrado && d.FechaVencimiento is { } v && v < hoy,
        d.DocumentoId, d.Observacion, d.Estado, d.FechaRegistro, d.MotivoAnulacion, d.FechaAnulacion);

    /// <summary>Checklist por tipo: pendiente (sin registro vigente de registro), vencido o vigente.</summary>
    public static List<ChecklistDto> Checklist(IReadOnlyList<DocumentoIngreso> registros, DateOnly hoy) =>
        [.. TipoDocumentoIngreso.Validos.Select(t =>
        {
            var ultimo = registros.Where(r => r.Tipo == t && r.Estado == EstadoDocumentoIngreso.Registrado)
                .OrderByDescending(r => r.FechaEmision).ThenByDescending(r => r.Id).FirstOrDefault();
            var estado = ultimo is null ? "pendiente" : ultimo.FechaVencimiento is { } v && v < hoy ? "vencido" : "vigente";
            return new ChecklistDto(t, estado);
        })];

    public static object Respuesta(IReadOnlyList<DocumentoIngreso> registros)
    {
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        return new
        {
            checklist = Checklist(registros, hoy),
            items = registros.OrderByDescending(r => r.FechaRegistro).ThenByDescending(r => r.Id).Select(r => Dto(r, hoy)).ToList(),
        };
    }

    public static void MapDocumentosIngreso(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}/documentos-ingreso").RequireAuthorization();

        g.MapGet("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IDocumentoIngresoRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorCon(http, ctx, "ver", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await Visible(http, actor, inst, id, personas, ct)) return Results.NotFound();
            return Results.Ok(Respuesta(await repo.ListarDePersonaAsync(inst, id, ct)));
        });

        g.MapPost("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IDocumentoIngresoRepositorio repo, Gente360DbContext db, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            if (await ActorCon(http, ctx, "editar", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await Visible(http, actor, inst, id, personas, ct)) return Results.NotFound();

            if (!http.Request.HasFormContentType) return Invalido("archivo", "La solicitud debe ser multipart/form-data.");
            if (http.Request.ContentLength > TamanoMaximo + SobrecargaMultipart) return Excedido();
            var limite = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (limite is { IsReadOnly: false }) limite.MaxRequestBodySize = TamanoMaximo + SobrecargaMultipart;
            IFormCollection form;
            try { form = await http.Request.ReadFormAsync(ct); }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { return Excedido(); }
            catch (InvalidDataException) { return Excedido(); }

            var tipo = Limpio(form["tipo"])?.ToLowerInvariant();
            if (tipo is null || !TipoDocumentoIngreso.Validos.Contains(tipo)) return Invalido("tipo", "El tipo de documento no es v\u00e1lido.");
            if (!DateOnly.TryParseExact(Limpio(form["fechaEmision"]), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var emision))
                return Invalido("fechaEmision", "La fecha de emisi\u00f3n es obligatoria (aaaa-mm-dd).");
            var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
            if (emision > hoy) return Invalido("fechaEmision", "La fecha de emisi\u00f3n no puede ser futura.");
            DateOnly? vencimiento = null;
            if (Limpio(form["fechaVencimiento"]) is { } vtxt)
            {
                if (!DateOnly.TryParseExact(vtxt, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var v))
                    return Invalido("fechaVencimiento", "La fecha de vencimiento no es v\u00e1lida (aaaa-mm-dd).");
                if (v < emision) return Invalido("fechaVencimiento", "El vencimiento no puede ser anterior a la emisi\u00f3n.");
                vencimiento = v;
            }
            var observacion = Limpio(form["observacion"]);
            if (observacion?.Length > 1000) return Invalido("observacion", "M\u00e1ximo 1000 caracteres.");

            var archivo = form.Files.GetFile("archivo");
            if (archivo is { Length: > TamanoMaximo }) return Excedido();
            string? nombre = null;
            if (archivo is { Length: > 0 })
            {
                nombre = Path.GetFileName(archivo.FileName);
                if (string.IsNullOrWhiteSpace(nombre) || !DocumentosEndpoints.Extensiones.Contains(Path.GetExtension(nombre)))
                    return Invalido("archivo", "Tipo de archivo no permitido.");
            }

            Documento? adjunto = null;
            if (archivo is { Length: > 0 } && nombre is not null)
            {
                var tipoDocId = await TiposDocumentalesPersona.AsegurarIngresoAsync(db, inst, ct);
                string huella, referencia;
                await using (var s = archivo.OpenReadStream())
                {
                    huella = await CalculadoraHuella.Sha256Async(s, ct);
                    s.Position = 0;
                    referencia = await almacen.GuardarAsync(s, nombre, ct);
                }
                adjunto = new Documento
                {
                    PersonaId = id, TipoDocumentalId = tipoDocId, Nombre = nombre, HuellaSha256 = huella,
                    ReferenciaObjeto = referencia, TamanoBytes = archivo.Length, Confidencialidad = ConfidencialidadDe(tipo),
                };
            }

            var registro = new DocumentoIngreso
            {
                PersonaId = id, Tipo = tipo, FechaEmision = emision, FechaVencimiento = vencimiento, Observacion = observacion,
            };
            await repo.RegistrarAsync(inst, registro, adjunto, actor.Id, ct);
            return Results.Json(Dto(registro, hoy), statusCode: StatusCodes.Status201Created);
        }).DisableAntiforgery();

        g.MapPost("/{did:long}/anular", async (long id, long did, AnulacionDto dto, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IDocumentoIngresoRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorCon(http, ctx, "editar", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await Visible(http, actor, inst, id, personas, ct)) return Results.NotFound();
            var motivo = Limpio(dto.Motivo);
            if (motivo is null) return Invalido("motivo", "El motivo es obligatorio.");
            if (motivo.Length > 500) return Invalido("motivo", "M\u00e1ximo 500 caracteres.");
            if (await repo.ObtenerAsync(inst, did, ct) is not { } r || r.PersonaId != id) return Results.NotFound();
            return await repo.AnularAsync(inst, did, motivo, actor.Id, ct) switch
            {
                ResultadoAnulacionIngreso.Anulado => Results.NoContent(),
                ResultadoAnulacionIngreso.YaAnulado => Results.Conflict(new { error = "El documento ya est\u00e1 anulado." }),
                _ => Results.NotFound(),
            };
        });

        g.MapGet("/{did:long}/archivo", async (long id, long did, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IDocumentoIngresoRepositorio repo, IDocumentoRepositorio documentos, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            if (await ActorCon(http, ctx, "ver", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (!await Visible(http, actor, inst, id, personas, ct)) return Results.NotFound();
            return await Archivo(inst, id, did, repo, documentos, almacen, ct);
        });

        // Autoservicio: solo lectura de los propios; la autoridad es el enlace usuario-persona.
        app.MapGet("/me/documentos-ingreso", async (HttpContext http, ContextoInstitucionPeticion ctx, IDocumentoIngresoRepositorio repo, CancellationToken ct) =>
        {
            var (error, inst, personaId) = await Propia(http, ctx, ct);
            if (error is not null) return error;
            return Results.Ok(Respuesta(await repo.ListarDePersonaAsync(inst, personaId, ct)));
        }).RequireAuthorization();

        app.MapGet("/me/documentos-ingreso/{did:long}/archivo", async (long did, HttpContext http, ContextoInstitucionPeticion ctx,
            IDocumentoIngresoRepositorio repo, IDocumentoRepositorio documentos, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            var (error, inst, personaId) = await Propia(http, ctx, ct);
            if (error is not null) return error;
            return await Archivo(inst, personaId, did, repo, documentos, almacen, ct);
        }).RequireAuthorization();
    }

    /// <summary>Hoja de delincuencia y dictamen m\u00e9dico son sensibles: solo se sirven por este m\u00f3dulo, no por la lista gen\u00e9rica.</summary>
    private static string ConfidencialidadDe(string tipo) => tipo switch
    {
        TipoDocumentoIngreso.HojaDelincuencia or TipoDocumentoIngreso.DictamenMedico => NivelConfidencialidad.Confidencial,
        _ => NivelConfidencialidad.Normal,
    };

    private static async Task<IResult> Archivo(long inst, long personaId, long did, IDocumentoIngresoRepositorio repo,
        IDocumentoRepositorio documentos, IAlmacenObjetos almacen, CancellationToken ct)
    {
        if (await repo.ObtenerAsync(inst, did, ct) is not { } r || r.PersonaId != personaId || r.DocumentoId is not { } docId) return Results.NotFound();
        if (await documentos.ObtenerAsync(inst, docId, ct) is not { } doc) return Results.NotFound();
        return await DocumentosEndpoints.Descargar(doc, almacen, ct);
    }

    private static async Task<(IResult? Error, long Inst, long PersonaId)> Propia(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return (Results.StatusCode(StatusCodes.Status403Forbidden), 0, 0);
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return (Results.StatusCode(StatusCodes.Status403Forbidden), 0, 0);
        if (actor.PersonaId is not { } personaId)
            return (Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." }), 0, 0);
        return (null, inst, personaId);
    }

    private static async Task<bool> Visible(HttpContext http, Usuario actor, long inst, long id, IPersonaRepositorio personas, CancellationToken ct) =>
        await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, http.RequestServices.GetRequiredService<IAlcancePoblacion>(), ct)
        && await personas.ObtenerAsync(inst, id, ct) is not null;

    private static async Task<Usuario?> ActorCon(HttpContext http, ContextoInstitucionPeticion ctx, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null } && actor.InstitucionId == inst
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion) ? actor : null;
    }

    private static string? Limpio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static IResult Excedido() =>
        Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "El archivo excede el tama\u00f1o m\u00e1ximo permitido.",
            detail: $"M\u00e1ximo {TamanoMaximo} bytes.");

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] }, statusCode: StatusCodes.Status422UnprocessableEntity);
}
