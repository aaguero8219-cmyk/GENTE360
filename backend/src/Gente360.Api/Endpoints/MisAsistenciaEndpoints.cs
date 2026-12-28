using Microsoft.EntityFrameworkCore;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de asistencia: el funcionario registra sus propias marcas. La persona se deriva del actor
/// autenticado (Usuario.PersonaId), nunca del cuerpo de la peticion. Exige el permiso asistencia.marcar.
/// </summary>
public static class MisAsistenciaEndpoints
{
    public sealed record MarcaAlta(TipoMarca Tipo, OrigenMarca Origen, double? Latitud = null, double? Longitud = null, int? ExactitudMetros = null);

    public sealed record MarcaDto(long Id, long PersonaId, DateOnly Fecha, DateTimeOffset Momento, TipoMarca Tipo, OrigenMarca Origen, bool? DentroDelSitio = null);

    public sealed record MiAsistenciaDto(IReadOnlyList<ResultadoDia> Dias, IReadOnlyList<MarcaDto> Marcas);

    public sealed record SolicitudAlta(TipoSolicitudAsistencia Tipo, DateOnly Fecha, TimeOnly? HoraEntradaPropuesta,
        TimeOnly? HoraSalidaPropuesta, string? Motivo, long? MotivoId = null);

    public sealed record SolicitudDto(long Id, long PersonaId, DateOnly Fecha, TipoSolicitudAsistencia Tipo,
        TimeOnly? HoraEntradaPropuesta, TimeOnly? HoraSalidaPropuesta, string Motivo, EstadoSolicitudAsistencia Estado,
        string? ResueltoPor, DateTimeOffset? FechaResolucion, string? MotivoResolucion, long? MotivoId = null, string? MotivoNombre = null);

    public sealed record MotivoFuncionarioDto(long Id, string Nombre, IReadOnlyList<string> AplicaA);

    private static SolicitudDto Dto(SolicitudAsistencia s, IReadOnlyDictionary<long, string>? motivos = null) => new(s.Id, s.PersonaId, s.Fecha, s.Tipo,
        s.HoraEntradaPropuesta, s.HoraSalidaPropuesta, s.Motivo, s.Estado, s.ResueltoPor, s.FechaResolucion, s.MotivoResolucion, s.MotivoId,
        s.MotivoId is { } m && motivos is not null && motivos.TryGetValue(m, out var n) ? n : null);

    private const string EntidadSolicitud = "solicitudasistencia";

    /// <summary>Actor autenticado de la institucion actual con asistencia.marcar y ligado a una persona; si no, el resultado de rechazo.</summary>
    private static async Task<(long Inst, long ActorId, long PersonaId, IResult? Error)> ActorAsync(
        HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return (0, 0, 0, Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
            || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "asistencia", "marcar"))
            return (0, 0, 0, Results.StatusCode(StatusCodes.Status403Forbidden));
        if (actor.PersonaId is not { } personaId)
            return (0, 0, 0, Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." }));
        return (inst, actor.Id, personaId, null);
    }

    public static void MapMisAsistencia(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/asistencia").RequireAuthorization();

        g.MapPost("/marcas", async (MarcaAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IMarcaRepositorio marcas, IReloj reloj, IResolutorSitio resolutorSitio, Gente360DbContext db, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
                || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "asistencia", "marcar"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } personaId)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            if (!Enum.IsDefined(a.Tipo) || !Enum.IsDefined(a.Origen))
                return Results.BadRequest(new { error = "Tipo u origen de marca inv\u00e1lido." });

            // Ubicacion opcional: una coordenada incompleta o fuera de rango se descarta, nunca rechaza la marca.
            double? lat = null, lng = null;
            int? exactitud = null;
            if (a.Latitud is { } la && a.Longitud is { } lo
                && double.IsFinite(la) && double.IsFinite(lo) && Math.Abs(la) <= 90 && Math.Abs(lo) <= 180)
            {
                lat = la;
                lng = lo;
                exactitud = a.ExactitudMetros is >= 0 ? a.ExactitudMetros : null;
            }

            var hoy = reloj.HoyCR();
            var unidadId = await db.Personas.Where(p => p.Id == personaId && p.InstitucionId == inst)
                .Select(p => p.UnidadId).FirstOrDefaultAsync(ct);
            var sitio = await resolutorSitio.SitioEfectivoAsync(inst, personaId, unidadId, hoy, ct);

            var m = await marcas.RegistrarAsync(inst, new Marca
            {
                PersonaId = personaId,
                Fecha = hoy,
                Momento = DateTimeOffset.UtcNow,
                Tipo = a.Tipo,
                Origen = a.Origen,
                CreadoPor = actor.Id.ToString(),
                Latitud = lat,
                Longitud = lng,
                ExactitudMetros = exactitud,
                SitioTrabajoId = sitio?.Id,
                DentroDelSitio = EvaluadorGeocerca.DentroDelSitio(lat, lng, sitio),
            }, ct);
            return Results.Ok(new MarcaDto(m.Id, m.PersonaId, m.Fecha, m.Momento, m.Tipo, m.Origen, m.DentroDelSitio));
        });

        g.MapGet("", async (DateOnly desde, DateOnly hasta, HttpContext http, ContextoInstitucionPeticion ctx,
            CalculadoraAsistencia calculadora, IMarcaRepositorio marcas, CancellationToken ct) =>
        {
            var (inst, _, personaId, error) = await ActorAsync(http, ctx, ct);
            if (error is not null) return error;
            if (hasta < desde || hasta.DayNumber - desde.DayNumber > 92)
                return Results.BadRequest(new { error = "Rango de fechas inv\u00e1lido (m\u00e1ximo 93 d\u00edas)." });

            var dias = await calculadora.CalcularAsync(inst, personaId, desde, hasta, ct);
            var lista = new List<MarcaDto>();
            for (var f = desde; f <= hasta; f = f.AddDays(1))
                lista.AddRange((await marcas.DelDiaAsync(inst, personaId, f, ct))
                    .Select(m => new MarcaDto(m.Id, m.PersonaId, m.Fecha, m.Momento, m.Tipo, m.Origen, m.DentroDelSitio)));
            return Results.Ok(new MiAsistenciaDto(dias, lista));
        });

        g.MapPost("/solicitudes", async (SolicitudAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, IMotivoAsistenciaRepositorio motivos, CancellationToken ct) =>
        {
            var (inst, actorId, personaId, error) = await ActorAsync(http, ctx, ct);
            if (error is not null) return error;
            if (!Enum.IsDefined(a.Tipo)) return Results.BadRequest(new { error = "Tipo de solicitud inv\u00e1lido." });
            var esCorreccion = a.Tipo == TipoSolicitudAsistencia.CorreccionMarca;
            if (esCorreccion && string.IsNullOrWhiteSpace(a.Motivo)) return Results.BadRequest(new { error = "El motivo es obligatorio." });
            if (esCorreccion && a.HoraEntradaPropuesta is null && a.HoraSalidaPropuesta is null)
                return Results.BadRequest(new { error = "Una correcci\u00f3n requiere al menos una hora propuesta (entrada o salida)." });
            if (!esCorreccion && a.MotivoId is null)
                return Results.BadRequest(new { error = "Debe seleccionar un motivo de justificaci\u00f3n." });
            if (a.HoraEntradaPropuesta is { } he && a.HoraSalidaPropuesta is { } hs && hs <= he)
                return Results.BadRequest(new { error = "La hora de salida debe ser posterior a la de entrada." });

            // El motivo del catalogo debe existir en la institucion, estar activo y aplicar al tipo solicitado.
            MotivoAsistencia? motivo = null;
            if (a.MotivoId is { } motivoId)
            {
                motivo = await motivos.ObtenerAsync(inst, motivoId, ct);
                if (motivo is null || !motivo.Activo
                    || !motivo.AplicaA.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .Contains(a.Tipo.ToString(), StringComparer.Ordinal))
                    return Results.BadRequest(new { error = "El motivo no es v\u00e1lido para este tipo de solicitud." });
            }
            // Justificacion sin texto libre: el nombre del motivo del catalogo hace de texto.
            var texto = string.IsNullOrWhiteSpace(a.Motivo) ? motivo!.Nombre : a.Motivo.Trim();

            var s = await solicitudes.CrearAsync(inst, new SolicitudAsistencia
            {
                PersonaId = personaId,
                Fecha = a.Fecha,
                Tipo = a.Tipo,
                HoraEntradaPropuesta = esCorreccion ? a.HoraEntradaPropuesta : null,
                HoraSalidaPropuesta = esCorreccion ? a.HoraSalidaPropuesta : null,
                MotivoId = a.MotivoId,
                Motivo = texto,
                Estado = EstadoSolicitudAsistencia.Solicitada,
                SolicitadoPor = actorId.ToString(),
            }, actorId, ct);
            return Results.Ok(Dto(s));
        });

        g.MapGet("/solicitudes", async (HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, IMotivoAsistenciaRepositorio motivosRepo, CancellationToken ct) =>
        {
            var (inst, _, personaId, error) = await ActorAsync(http, ctx, ct);
            if (error is not null) return error;
            // Incluye motivos inactivos: la solicitud conserva el nombre del motivo que se eligio.
            var motivos = (await motivosRepo.ListarAsync(inst, ct)).ToDictionary(m => m.Id, m => m.Nombre);
            return Results.Ok((await solicitudes.DePersonaAsync(inst, personaId, ct)).Select(s => Dto(s, motivos)));
        });

        g.MapPost("/solicitudes/{id:long}/cancelar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, CancellationToken ct) =>
        {
            var (inst, actorId, personaId, error) = await ActorAsync(http, ctx, ct);
            if (error is not null) return error;
            var s = await solicitudes.ObtenerAsync(inst, id, ct);
            // Ajena e inexistente se indistinguen (404): no se revela la existencia de solicitudes de otros.
            if (s is null || s.PersonaId != personaId) return Results.NotFound();
            if (s.Estado != EstadoSolicitudAsistencia.Solicitada)
                return Results.Conflict(new { error = "Solo se puede cancelar una solicitud pendiente." });
            s.Estado = EstadoSolicitudAsistencia.Cancelada;
            s.ResueltoPor = actorId.ToString();
            s.FechaResolucion = DateTimeOffset.UtcNow;
            await solicitudes.GuardarAsync(ct);
            return Results.Ok(Dto(s));
        });

        // Motivos activos del catalogo para armar el formulario del funcionario (el catalogo completo es de RH).
        g.MapGet("/motivos", async (HttpContext http, ContextoInstitucionPeticion ctx,
            IMotivoAsistenciaRepositorio motivos, CancellationToken ct) =>
        {
            var (inst, _, _, error) = await ActorAsync(http, ctx, ct);
            if (error is not null) return error;
            return Results.Ok((await motivos.ListarAsync(inst, ct)).Where(m => m.Activo)
                .Select(m => new MotivoFuncionarioDto(m.Id, m.Nombre,
                    m.AplicaA.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))).ToList());
        });

        g.MapGet("/solicitudes/{id:long}/adjuntos", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, IDocumentoRepositorio documentos, CancellationToken ct) =>
        {
            var (inst, _, personaId, error) = await ActorAsync(http, ctx, ct);
            if (error is not null) return error;
            var s = await solicitudes.ObtenerAsync(inst, id, ct);
            if (s is null || s.PersonaId != personaId) return Results.NotFound();
            return Results.Ok((await documentos.ListarAsync(inst, personaId, EntidadSolicitud, id, ct)).Select(DocumentosEndpoints.Dto));
        });

        // Adjunto de respaldo (p. ej. constancia medica): se guarda como Documento de la persona ligado por entidad.
        g.MapPost("/solicitudes/{id:long}/adjuntos", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IConfiguration config, ISolicitudAsistenciaRepositorio solicitudes, IDocumentoRepositorio documentos,
            Gente360DbContext db, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            var (inst, actorId, personaId, error) = await ActorAsync(http, ctx, ct);
            if (error is not null) return error;
            var s = await solicitudes.ObtenerAsync(inst, id, ct);
            if (s is null || s.PersonaId != personaId) return Results.NotFound();
            if (s.Estado != EstadoSolicitudAsistencia.Solicitada)
                return Results.Conflict(new { error = "Solo se pueden adjuntar archivos a una solicitud pendiente." });
            if (!http.Request.HasFormContentType) return Invalido("archivo", "La solicitud debe ser multipart/form-data.");

            var maximo = config.GetValue("Documentos:TamanoMaximoBytes", DocumentosEndpoints.TamanoMaximoPorDefecto);
            var tope = maximo + 1024 * 1024;
            if (http.Request.ContentLength > tope) return Excedido(maximo);
            var limite = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (limite is { IsReadOnly: false }) limite.MaxRequestBodySize = tope;
            IFormCollection form;
            try { form = await http.Request.ReadFormAsync(ct); }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { return Excedido(maximo); }
            catch (InvalidDataException) { return Excedido(maximo); }

            var archivo = form.Files.GetFile("archivo");
            if (archivo is null || archivo.Length == 0) return Invalido("archivo", "El archivo es obligatorio y no puede estar vac\u00edo.");
            if (archivo.Length > maximo) return Excedido(maximo);
            var nombre = Path.GetFileName(archivo.FileName);
            if (string.IsNullOrWhiteSpace(nombre) || nombre.Length > 300 || !DocumentosEndpoints.Extensiones.Contains(Path.GetExtension(nombre)))
                return Invalido("archivo", "Tipo de archivo no permitido (pdf, png, jpg, jpeg, doc, docx, xls, xlsx, txt).");

            var tipoId = await TiposDocumentalesPersona.AsegurarAdjuntoAsistenciaAsync(db, inst, ct);
            string huella, referencia;
            await using (var st = archivo.OpenReadStream())
            {
                huella = await CalculadoraHuella.Sha256Async(st, ct);
                st.Position = 0;
                referencia = await almacen.GuardarAsync(st, nombre, ct);
            }
            var doc = new Documento
            {
                PersonaId = personaId, TipoDocumentalId = tipoId, Nombre = nombre, HuellaSha256 = huella,
                ReferenciaObjeto = referencia, TamanoBytes = archivo.Length, Confidencialidad = NivelConfidencialidad.Normal,
                EntidadTipo = EntidadSolicitud, EntidadId = id,
            };
            return await documentos.AgregarAsync(inst, actorId, doc, ct) == ResultadoDocumento.Creado
                ? Results.Json(DocumentosEndpoints.Dto(doc), statusCode: StatusCodes.Status201Created)
                : Results.NotFound();
        }).DisableAntiforgery();
    }

    private static IResult Excedido(long maximo) =>
        Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "El archivo excede el tama\u00f1o m\u00e1ximo permitido.",
            detail: $"M\u00e1ximo {maximo} bytes.");

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
