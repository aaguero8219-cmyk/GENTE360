using System.Globalization;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Documentos del expediente (minimo del Incremento 1): carga con huella SHA-256 y listado de metadatos.
/// El contenido va al almacen de objetos, NUNCA a la base. Subir = personas.editar; listar = personas.ver.
/// Sin verificacion de firma, versionado ni QR (Incremento 2); sin antivirus (incremento posterior).
/// </summary>
public static class DocumentosEndpoints
{
    public const string Recurso = "personas";
    /// <summary>Tamano maximo por defecto (10 MB); configurable con Documentos:TamanoMaximoBytes.</summary>
    public const long TamanoMaximoPorDefecto = 10 * 1024 * 1024;
    private const long SobrecargaMultipart = 1024 * 1024;

    internal static readonly HashSet<string> Extensiones = new(StringComparer.OrdinalIgnoreCase)
        { ".pdf", ".png", ".jpg", ".jpeg", ".doc", ".docx", ".xls", ".xlsx", ".txt" };

    public static void MapDocumentos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}/documentos").RequireAuthorization();

        g.MapGet("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IDocumentoRepositorio repo, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "ver", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct)) return Results.NotFound();
            var entTipo = http.Request.Query["entidadTipo"].ToString().Trim();
            long? entId = null;
            if (http.Request.Query.ContainsKey("entidadId"))
            {
                if (!long.TryParse(http.Request.Query["entidadId"], NumberStyles.None, CultureInfo.InvariantCulture, out var eid))
                    return Invalido("entidadId", "El identificador de la entidad no es v\u00e1lido.");
                entId = eid;
            }
            var docs = await repo.ListarAsync(inst, id, entTipo.Length == 0 ? null : entTipo, entId, ct);
            return Results.Ok((await VisiblesAsync(http, inst, docs, ct)).Select(Dto));
        });

        g.MapGet("/{docId:long}", async (long id, long docId, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IDocumentoRepositorio repo, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "ver", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct)) return Results.NotFound();
            if (await repo.ObtenerAsync(inst, docId, ct) is not { } doc || doc.PersonaId != id) return Results.NotFound();
            // Un documento no-normal sin clearance se oculta como inexistente (404, no 403).
            if ((await VisiblesAsync(http, inst, [doc], ct)).Count == 0) return Results.NotFound();
            return await Descargar(doc, almacen, ct);
        });

        // Es una API con JWT en cabecera (sin cookies): no aplica antiforgery de formularios.
        g.MapPost("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IConfiguration config,
            IPersonaRepositorio personas, IDocumentoRepositorio repo, IAlmacenObjetos almacen,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "editar", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            return await CargarAsync(http, inst, id, config, personas, repo, almacen, usuario, null, ct);
        }).DisableAntiforgery();
    }

    /// <summary>Destino que fija el servidor en la carga de autoservicio (el funcionario no elige persona, tipo documental libre ni confidencialidad).</summary>
    internal sealed record DestinoCarga(long TipoDocumentalId, string EntidadTipo, long EntidadId);

    /// <summary>Carga multipart compartida (RH y autoservicio): limites, extension, huella y almacen. La autorizacion la hace quien llama.</summary>
    internal static async Task<IResult> CargarAsync(HttpContext http, long inst, long id, IConfiguration config, IPersonaRepositorio personas,
        IDocumentoRepositorio repo, IAlmacenObjetos almacen, IContextoUsuario usuario,
        Func<IFormCollection, Task<(DestinoCarga? Destino, IResult? Rechazo)>>? destinoFijo, CancellationToken ct)
    {
        if (!http.Request.HasFormContentType) return Invalido("archivo", "La solicitud debe ser multipart/form-data.");
        // Limite ANTES de bufferear el formulario: Content-Length y tope de cuerpo del servidor (el exceso sobre el
        // archivo cubre los campos y los delimitadores multipart).
        var maximo = config.GetValue("Documentos:TamanoMaximoBytes", TamanoMaximoPorDefecto);
        var tope = maximo + SobrecargaMultipart;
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

        // Solo el nombre del archivo (sin ruta del cliente).
        var nombreArchivo = Path.GetFileName(archivo.FileName);
        if (string.IsNullOrWhiteSpace(nombreArchivo) || !Extensiones.Contains(Path.GetExtension(nombreArchivo)))
            return Invalido("archivo", "Tipo de archivo no permitido (pdf, png, jpg, jpeg, doc, docx, xls, xlsx, txt).");
        var nombre = form["nombre"].ToString().Trim();
        if (nombre.Length == 0) nombre = nombreArchivo;
        if (nombre.Length > 300) return Invalido("nombre", "M\u00e1ximo 300 caracteres.");

        long tipoId;
        string conf, entidadTipo;
        long? entidadId = null;
        if (destinoFijo is not null)
        {
            // Autoservicio: el servidor decide tipo, amarre y confidencialidad; lo que venga en el formulario no cuenta.
            var (destino, rechazo) = await destinoFijo(form);
            if (rechazo is not null) return rechazo;
            (tipoId, entidadTipo, entidadId, conf) = (destino!.TipoDocumentalId, destino.EntidadTipo, destino.EntidadId, NivelConfidencialidad.Normal);
        }
        else
        {
            if (!long.TryParse(form["tipoDocumentalId"], NumberStyles.None, CultureInfo.InvariantCulture, out tipoId))
                return Invalido("tipoDocumentalId", "El tipo documental es obligatorio.");
            conf = form["confidencialidad"].ToString().Trim().ToLowerInvariant();
            if (conf.Length == 0) conf = NivelConfidencialidad.Normal;
            if (!NivelConfidencialidad.Validos.Contains(conf))
                return Invalido("confidencialidad", "La confidencialidad no es v\u00e1lida (normal, confidencial, reservado).");

            // Amarre opcional a una fila del expediente: ambos campos o ninguno.
            entidadTipo = form["entidadTipo"].ToString().Trim();
            var entidadIdTxt = form["entidadId"].ToString().Trim();
            if ((entidadTipo.Length == 0) != (entidadIdTxt.Length == 0))
                return Invalido("entidadTipo", "Debe indicar entidadTipo y entidadId juntos, o ninguno.");
            if (entidadTipo.Length > 0)
            {
                if (entidadTipo.Length > 60) return Invalido("entidadTipo", "M\u00e1ximo 60 caracteres.");
                if (!long.TryParse(entidadIdTxt, NumberStyles.None, CultureInfo.InvariantCulture, out var eid))
                    return Invalido("entidadId", "El identificador de la entidad no es v\u00e1lido.");
                entidadId = eid;
            }
        }

        // Validar ANTES de escribir en el almacen para no dejar objetos huerfanos por entradas invalidas.
        if (await personas.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();
        if (!await repo.TipoDocumentalValidoAsync(inst, tipoId, ct))
            return Invalido("tipoDocumentalId", "El tipo documental no existe en la instituci\u00f3n.");

        string huella, referencia;
        await using (var s = archivo.OpenReadStream())
        {
            huella = await CalculadoraHuella.Sha256Async(s, ct);
            s.Position = 0; // IFormFile expone un stream con busqueda (buffer en memoria/disco)
            referencia = await almacen.GuardarAsync(s, nombreArchivo, ct);
        }

        var doc = new Documento
        {
            PersonaId = id, TipoDocumentalId = tipoId, Nombre = nombre, HuellaSha256 = huella,
            ReferenciaObjeto = referencia, TamanoBytes = archivo.Length, Confidencialidad = conf,
            EntidadTipo = entidadTipo.Length == 0 ? null : entidadTipo, EntidadId = entidadId,
        };
        return await repo.AgregarAsync(inst, usuario.UsuarioId, doc, ct) switch
        {
            ResultadoDocumento.Creado => Results.Json(Dto(doc), statusCode: StatusCodes.Status201Created),
            ResultadoDocumento.TipoDocumentalInvalido => Invalido("tipoDocumentalId", "El tipo documental no existe en la instituci\u00f3n."),
            _ => Results.NotFound(),
        };
    }

    /// <summary>Respuesta de descarga compartida (RH y autoservicio): abre el objeto del almacen y lo entrega como adjunto con el nombre del documento.</summary>
    internal static async Task<IResult> Descargar(Documento doc, IAlmacenObjetos almacen, CancellationToken ct)
    {
        Stream contenido;
        try { contenido = await almacen.AbrirAsync(doc.ReferenciaObjeto, ct); }
        catch (FileNotFoundException) { return Results.NotFound(); }
        return Results.File(contenido, "application/octet-stream", fileDownloadName: doc.Nombre);
    }

    /// <summary>Solo metadatos: ni el contenido ni la referencia interna al almacen salen por la API.</summary>
    internal static object Dto(Documento d) => new
    {
        d.Id, d.PersonaId, d.TipoDocumentalId, d.Nombre, huellaSha256 = d.HuellaSha256, d.TamanoBytes,
        d.Confidencialidad, d.CreadoPor, d.Fecha, d.EntidadTipo, d.EntidadId,
    };

    private static bool EsNormal(Documento d) => d.Confidencialidad == NivelConfidencialidad.Normal;

    /// <summary>Unica clearance de documentos no-normales en este incremento: discapacidad.ver (admin pasa dentro de IAutorizacion).</summary>
    private static async Task<bool> LiberaNoNormal(HttpContext http, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "discapacidad", "ver");
    }

    /// <summary>
    /// Documentos que el actor puede ver. Regla general: los normales siempre; los no normales solo con
    /// <see cref="LiberaNoNormal"/>. Inc 38: la resolucion salarial firmada (lleva montos) tiene su PROPIA regla, que reemplaza a la
    /// de confidencialidad: la ve quien tiene planilla.ver (<see cref="PlanillaReservada"/>: sin bypass de administracion y con el
    /// modulo activo) o es firmante (aprobador de la cadena) de la accion que la tiene ligada; discapacidad.ver no hace falta ni
    /// alcanza. El alcance de personas.ver lo verifica el llamador.
    /// </summary>
    private static async Task<List<Documento>> VisiblesAsync(HttpContext http, long inst, IReadOnlyList<Documento> docs, CancellationToken ct)
    {
        if (docs.Count == 0) return [];
        var db = http.RequestServices.GetRequiredService<Gente360DbContext>();
        var tipoId = await db.TiposDocumentales.AsNoTracking()
            .Where(t => t.InstitucionId == inst && t.Codigo == Infraestructura.Firma.TiposDocumentalesFirma.ResolucionAccionSalarialFirmada)
            .Select(t => (long?)t.Id).FirstOrDefaultAsync(ct);
        var salariales = docs.Where(d => tipoId is not null && d.TipoDocumentalId == tipoId).Select(d => d.Id).ToHashSet();

        var permitidas = new HashSet<long>();
        if (salariales.Count > 0)
        {
            if (await PlanillaReservada.PuedeAsync(http, "ver", ct)) permitidas = salariales;
            else if (await ActorHelper.CargarAsync(http, ct) is { PersonaId: { } pid })
            {
                var ids = salariales.ToList();
                permitidas = (await (
                    from s in db.SolicitudesAccionPersonal.AsNoTracking()
                    join a in db.AprobacionesAccion.AsNoTracking()
                        on new { Id = s.Id, s.InstitucionId } equals new { Id = a.SolicitudId, a.InstitucionId }
                    where s.InstitucionId == inst && s.ResolucionDocumentoId != null && ids.Contains(s.ResolucionDocumentoId.Value)
                        && a.AprobadorPersonaId == pid
                    select s.ResolucionDocumentoId!.Value).ToListAsync(ct)).ToHashSet();
            }
        }

        var libera = docs.Any(d => !salariales.Contains(d.Id) && !EsNormal(d)) && await LiberaNoNormal(http, ct);
        return docs.Where(d => salariales.Contains(d.Id) ? permitidas.Contains(d.Id) : EsNormal(d) || libera).ToList();
    }

    private static async Task<bool> Puede(HttpContext http, ContextoInstitucionPeticion ctx, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return false;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion);
    }

    private static IResult TamanoExcedido(long maximo) =>
        Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "El archivo excede el tama\u00f1o m\u00e1ximo permitido.",
            detail: $"M\u00e1ximo {maximo} bytes.");

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
