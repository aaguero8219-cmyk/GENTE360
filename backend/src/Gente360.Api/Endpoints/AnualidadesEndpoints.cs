using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Anualidades;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Periodos y anualidades del expediente (Inc 39): vacaciones vigentes, anios de servicio en la institucion y tiempo reconocido
/// de otras instituciones. Leer = expediente.ver; registrar y anular = anualidades.gestionar; aprobar y rechazar =
/// anualidades.aprobar, siempre otra persona que quien registro. Nadie registra ni resuelve lo propio.
/// </summary>
public static class AnualidadesEndpoints
{
    public const string Recurso = "anualidades";

    public sealed record VacacionesDto(bool TienePrograma, decimal TotalDisponible, IReadOnlyList<SaldoPeriodo> Vigentes, IReadOnlyList<SaldoPeriodo> Agotados);
    public sealed record AnioDto(int Numero, DateOnly Desde, DateOnly? Hasta, string Situacion, long? ReconocimientoId, string? Resolucion, DateOnly? Rige);
    public sealed record InstitucionDto(string Nombre, DateOnly FechaIngreso, int Cumplidas, int Reconocidas, IReadOnlyList<AnioDto> Anios);
    public sealed record ReconocimientoDto(long Id, string Origen, string? Entidad, int? PrimerAnio, int? UltimoAnio, DateOnly? Desde, DateOnly? Hasta,
        int Cantidad, DateOnly Rige, string Resolucion, long? DocumentoId, string? Observacion, string Estado, bool TraslapaServicio, bool PuedeResolver,
        DateTimeOffset FechaCreacion, DateTimeOffset? FechaResolucion, string? MotivoResolucion);
    public sealed record PeriodosDto(DateOnly Corte, VacacionesDto Vacaciones, InstitucionDto Institucion, int ReconocidasOtras, IReadOnlyList<ReconocimientoDto> Registros);
    public sealed record AnualidadAlta(string? Origen, string? Entidad, int? PrimerAnio, DateOnly? Desde, DateOnly? Hasta, int? Cantidad,
        DateOnly? Rige, string? Resolucion, long? DocumentoId, string? Observacion);
    public sealed record MotivoAlta(string? Motivo);

    public static void MapAnualidades(this IEndpointRouteBuilder app)
    {
        app.MapGet("/personas/{id:long}/periodos", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IAutorizacion autorizacion, CancellationToken ct) =>
        {
            var (actor, error) = await AccesoAsync(id, "expediente", "ver", http, ctx, ct);
            return error ?? await ArmarAsync(http, ctx.InstitucionId!.Value, id, actor!, autorizacion.Puede(actor!, Recurso, "aprobar"), ct);
        }).RequireAuthorization();

        app.MapGet("/me/periodos", async (HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct) =>
        {
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (ctx.InstitucionId is not { } inst || actor is null || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } personaId)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            return await ArmarAsync(http, inst, personaId, actor, false, ct);
        }).RequireAuthorization();

        app.MapPost("/personas/{id:long}/anualidades", async (long id, AnualidadAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IPeriodoNoComputableRepositorio periodos, IReconocimientoAnualidadRepositorio repo, IReloj reloj, CancellationToken ct) =>
        {
            var (actor, error) = await AccesoAsync(id, Recurso, "gestionar", http, ctx, ct);
            if (error is not null) return error;
            if (actor!.PersonaId == id) return Results.Conflict(new { error = "No puede registrar sus propias anualidades." });
            var inst = ctx.InstitucionId!.Value;
            var hoy = reloj.HoyCR();

            if (!Enum.TryParse<OrigenAnualidad>(a.Origen, true, out var origen) || !Enum.IsDefined(origen)) return Invalido("origen", "Indique si es servicio en la instituci\u00f3n o en otra.");
            var resolucion = a.Resolucion?.Trim() ?? "";
            if (resolucion.Length is 0 or > 100) return Invalido("resolucion", "La resoluci\u00f3n u oficio es obligatoria (hasta 100 caracteres).");
            if (a.Rige is not { } rige) return Invalido("rige", "La fecha de rige es obligatoria.");
            if (a.Cantidad is not (>= 1 and <= 60) || a.Cantidad is not { } cantidad) return Invalido("cantidad", "La cantidad de anualidades debe estar entre 1 y 60.");
            if (a.Observacion?.Trim().Length > 1000) return Invalido("observacion", "La observaci\u00f3n no puede superar los 1000 caracteres.");
            var r = new ReconocimientoAnualidad
            {
                InstitucionId = inst, PersonaId = id, Origen = origen, Cantidad = cantidad, Rige = rige, Resolucion = resolucion,
                DocumentoId = a.DocumentoId, Observacion = string.IsNullOrWhiteSpace(a.Observacion) ? null : a.Observacion.Trim(),
                RegistradoPor = actor.Id, FechaCreacion = DateTimeOffset.UtcNow,
            };
            if (origen == OrigenAnualidad.Institucion)
            {
                if (a.PrimerAnio is not (>= 1 and <= 100) || a.PrimerAnio is not { } primero) return Invalido("primerAnio", "Indique el primer a\u00f1o de servicio que se reconoce.");
                var persona = (await personas.ObtenerAsync(inst, id, ct))!;
                var noComputables = await periodos.ListarAsync(inst, id, ct);
                var cumplidos = CalculadoraAnualidades.Cumplidos(persona.FechaIngreso, hoy, noComputables);
                if (primero + cantidad - 1 > cumplidos)
                    return Invalido("cantidad", $"La persona ha cumplido {cumplidos} a\u00f1os de servicio: no se puede reconocer m\u00e1s all\u00e1 de ese a\u00f1o.");
                var ultimo = CalculadoraAnualidades.Anios(persona.FechaIngreso, hoy, noComputables, [])[primero + cantidad - 2];
                if (rige <= ultimo.Hasta) return Invalido("rige", $"La \u00faltima anualidad que se reconoce se cumpli\u00f3 el {ultimo.Hasta:dd/MM/yyyy}: debe regir despu\u00e9s de esa fecha.");
                r.PrimerAnio = primero;
            }
            else
            {
                var entidad = a.Entidad?.Trim() ?? "";
                if (entidad.Length is 0 or > 200) return Invalido("entidad", "La instituci\u00f3n donde labor\u00f3 es obligatoria (hasta 200 caracteres).");
                if (a.Desde is not { } desde) return Invalido("desde", "La fecha de inicio es obligatoria.");
                if (a.Hasta is not { } hasta) return Invalido("hasta", "La fecha final es obligatoria.");
                if (hasta < desde) return Invalido("hasta", "La fecha final no puede ser anterior a la inicial.");
                if (hasta > hoy) return Invalido("hasta", "La fecha final no puede ser futura.");
                var maximo = CalculadoraAnualidades.MaximoTramo(desde, hasta);
                if (cantidad > maximo) return Invalido("cantidad", $"El per\u00edodo indicado sustenta como m\u00e1ximo {maximo}.");
                if (rige <= hasta) return Invalido("rige", "Debe regir despu\u00e9s de terminar el per\u00edodo servido.");
                (r.Entidad, r.Desde, r.Hasta) = (entidad, desde, hasta);
            }
            return await repo.AgregarAsync(r, ct) switch
            {
                ResultadoAnualidad.Ok => Results.Created($"/personas/{id}/periodos", new { r.Id }),
                ResultadoAnualidad.DocumentoInvalido => Invalido("documentoId", "El documento no existe o pertenece a otra persona."),
                ResultadoAnualidad.Traslape => Results.Conflict(new { error = "Ya hay un registro que cubre esos a\u00f1os o ese per\u00edodo." }),
                _ => Results.NotFound(),
            };
        }).RequireAuthorization();

        // Situacion en planilla y reintento del envio: solo quien gestiona o aprueba anualidades.
        app.MapGet("/personas/{id:long}/anualidades/pago", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, AnualidadesPlanilla pago, CancellationToken ct) =>
        {
            var (_, error) = await AccesoAsync(id, Recurso, "gestionar", http, ctx, ct);
            if (error is not null) (_, error) = await AccesoAsync(id, Recurso, "aprobar", http, ctx, ct);
            return error ?? Results.Ok(await pago.ConsultarAsync(ctx.InstitucionId!.Value, id, ct));
        }).RequireAuthorization();

        app.MapPost("/personas/{id:long}/anualidades/pago", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, AnualidadesPlanilla pago, CancellationToken ct) =>
        {
            var (actor, error) = await AccesoAsync(id, Recurso, "aprobar", http, ctx, ct);
            if (error is not null) return error;
            if (actor!.PersonaId == id) return Results.Conflict(new { error = "No puede enviar a planilla sus propias anualidades." });
            return Results.Ok(await pago.EnviarAsync(ctx.InstitucionId!.Value, id, actor.Id, ct));
        }).RequireAuthorization();

        MapResolver(app, "aprobar", EstadoAnualidad.Aprobado, "aprobar");
        MapResolver(app, "rechazar", EstadoAnualidad.Rechazado, "aprobar");
        MapResolver(app, "anular", EstadoAnualidad.Anulado, "gestionar");
    }

    private static void MapResolver(IEndpointRouteBuilder app, string ruta, EstadoAnualidad nuevo, string permiso) =>
        app.MapPost("/personas/{id:long}/anualidades/{rid:long}/" + ruta, async (long id, long rid, MotivoAlta? a, HttpContext http,
            ContextoInstitucionPeticion ctx, IReconocimientoAnualidadRepositorio repo, CancellationToken ct) =>
        {
            var (actor, error) = await AccesoAsync(id, Recurso, permiso, http, ctx, ct);
            if (error is not null) return error;
            var inst = ctx.InstitucionId!.Value;
            if (await repo.ObtenerAsync(inst, rid, ct) is not { } r || r.PersonaId != id) return Results.NotFound();
            if (actor!.PersonaId == id) return Results.Conflict(new { error = "No puede resolver sus propias anualidades." });
            var motivo = a?.Motivo?.Trim() ?? "";
            if (nuevo != EstadoAnualidad.Aprobado && motivo.Length is 0 or > 1000) return Invalido("motivo", "El motivo es obligatorio (hasta 1000 caracteres).");
            return await repo.ResolverAsync(inst, rid, nuevo, actor.Id, motivo.Length == 0 ? null : motivo, ct) switch
            {
                ResultadoAnualidad.Ok => Results.Ok(await PagarAsync(http, inst, id, nuevo, r.Estado, actor.Id, ct)),
                ResultadoAnualidad.MismaPersona => Results.Conflict(new { error = "Quien registr\u00f3 las anualidades no puede resolverlas: debe hacerlo otra persona." }),
                ResultadoAnualidad.EstadoInvalido => Results.Conflict(new { error = "El registro ya fue resuelto." }),
                _ => Results.NotFound(),
            };
        }).RequireAuthorization();

    /// <summary>
    /// La decision sobre la anualidad ya quedo guardada: si planilla no responde, no se deshace; la situacion queda "por enviar" y
    /// se reintenta desde el expediente. Rechazar o anular algo que nunca se aprobo no toca planilla.
    /// </summary>
    private static async Task<PagoAnualidades?> PagarAsync(HttpContext http, long inst, long personaId, EstadoAnualidad nuevo, EstadoAnualidad anterior,
        long actor, CancellationToken ct)
    {
        if (nuevo != EstadoAnualidad.Aprobado && anterior != EstadoAnualidad.Aprobado) return null;
        try { return await http.RequestServices.GetRequiredService<AnualidadesPlanilla>().EnviarAsync(inst, personaId, actor, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Anualidades")
                .LogError(ex, "No se pudo proponer en planilla las anualidades de la persona {Persona}", personaId);
            return null;
        }
    }

    /// <summary>403 sin permiso; 404 si la persona no existe, es de otra institucion o esta fuera del alcance del actor.</summary>
    private static async Task<(Usuario? Actor, IResult? Error)> AccesoAsync(long id, string recurso, string accion, HttpContext http,
        ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (await VacacionesEndpoints.ActorConPermiso(http, ctx, recurso, accion, ct) is not { } actor)
            return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        var personas = http.RequestServices.GetRequiredService<IPersonaRepositorio>();
        var inst = ctx.InstitucionId!.Value;
        if (await personas.ObtenerAsync(inst, id, ct) is null
            || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, http.RequestServices.GetRequiredService<IAlcancePoblacion>(), ct))
            return (null, Results.NotFound());
        return (actor, null);
    }

    private static async Task<IResult> ArmarAsync(HttpContext http, long inst, long personaId, Usuario actor, bool puedeAprobar, CancellationToken ct)
    {
        var s = http.RequestServices;
        if (await s.GetRequiredService<IPersonaRepositorio>().ObtenerAsync(inst, personaId, ct) is not { } persona) return Results.NotFound();
        var hoy = s.GetRequiredService<IReloj>().HoyCR();
        var saldo = await s.GetRequiredService<ISaldoVacacionesServicio>().CalcularAsync(inst, personaId, hoy, ct);
        var registros = await s.GetRequiredService<IReconocimientoAnualidadRepositorio>().ListarAsync(inst, personaId, ct);
        var noComputables = await s.GetRequiredService<IPeriodoNoComputableRepositorio>().ListarAsync(inst, personaId, ct);
        var nombre = await s.GetRequiredService<Gente360DbContext>().Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.Nombre).FirstOrDefaultAsync(ct);
        var anios = CalculadoraAnualidades.Anios(persona.FechaIngreso, hoy, noComputables, registros);

        // Vigente = en curso o con dias por disfrutar (o en rojo); el resto ya se agoto.
        var porVigencia = saldo.Periodos.ToLookup(p => !p.Cerrado || p.Disponible != 0m);
        return Results.Ok(new PeriodosDto(hoy,
            new VacacionesDto(saldo.TienePrograma, saldo.TotalDisponible, porVigencia[true].ToList(), porVigencia[false].ToList()),
            new InstitucionDto(nombre ?? "", persona.FechaIngreso, anios.Count(x => x.Situacion != SituacionAnio.EnCurso),
                anios.Count(x => x.Situacion == SituacionAnio.Reconocida),
                anios.Select(x => new AnioDto(x.Numero, x.Desde, x.Hasta, x.Situacion.ToString(), x.ReconocimientoId, x.Resolucion, x.Rige)).ToList()),
            registros.Where(r => r is { Origen: OrigenAnualidad.OtraInstitucion, Estado: EstadoAnualidad.Aprobado }).Sum(r => r.Cantidad),
            registros.Select(r => new ReconocimientoDto(r.Id, r.Origen.ToString(), r.Entidad, r.PrimerAnio, r.UltimoAnio, r.Desde, r.Hasta, r.Cantidad,
                r.Rige, r.Resolucion, r.DocumentoId, r.Observacion, r.Estado.ToString(),
                r.Origen == OrigenAnualidad.OtraInstitucion && r.Hasta >= persona.FechaIngreso,
                puedeAprobar && r.Estado == EstadoAnualidad.Registrado && r.RegistradoPor != actor.Id && actor.PersonaId != personaId,
                r.FechaCreacion, r.FechaResolucion, r.MotivoResolucion)).ToList()));
    }

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
