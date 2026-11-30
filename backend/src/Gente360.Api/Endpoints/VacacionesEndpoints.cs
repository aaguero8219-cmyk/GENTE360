using Gente360.Api.Seguridad;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Solicitudes de vacaciones: saldo, alta (RH/jefatura), bandeja y resolucion jerarquica.
/// Aprobar/rechazar: aprobador designado de la unidad de la persona o de uno de sus ancestros (NO gateado por poblacion),
/// o respaldo central (vacaciones.aprobar + alcance de poblacion). Separacion de deberes: nadie aprueba su propia solicitud.
/// </summary>
public static class VacacionesEndpoints
{
    public const int MaxDiasPeriodo = 366;

    public sealed record SolicitudAlta(DateOnly? FechaDesde, DateOnly? FechaHasta);
    public sealed record MotivoRechazo(string? Motivo);

    public sealed record SolicitudDto(
        long Id, long PersonaId, DateOnly FechaDesde, DateOnly FechaHasta, int DiasHabiles, string Estado, string? Observacion,
        long SolicitadoPor, long? AprobadoPor, DateTimeOffset? FechaResolucion, DateTimeOffset FechaCreacion);

    public sealed record SaldoDto(decimal Devengado, int Reservado, decimal Disponible, bool TienePrograma, IReadOnlyList<SolicitudDto> Solicitudes);

    public static void MapVacaciones(this IEndpointRouteBuilder app)
    {
        app.MapGet("/personas/{id:long}/vacaciones/saldo", async (long id, DateOnly? fecha, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, ISaldoVacacionesServicio saldos,
            ISolicitudVacacionesRepositorio solicitudes, IReloj reloj, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, "expediente", "ver", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            var s = await saldos.CalcularAsync(inst, id, fecha ?? reloj.HoyCR(), ct);
            var lista = (await solicitudes.ListarPorPersonaAsync(inst, id, ct)).Select(Dto).ToList();
            return Results.Ok(new SaldoDto(s.Devengado, s.Reservado, s.Disponible, s.TienePrograma, lista));
        }).RequireAuthorization();

        app.MapPost("/personas/{id:long}/vacaciones", async (long id, SolicitudAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, ISaldoVacacionesServicio saldos,
            ISolicitudVacacionesRepositorio solicitudes, IFeriadoRepositorio feriados, IReloj reloj, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, "expediente", "editar", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();

            var (s, error) = await CrearSolicitudAsync(inst, id, a, actor.Id, saldos, solicitudes, feriados, reloj, ct);
            if (error is not null) return error;
            return Results.Created($"/personas/{id}/vacaciones/saldo", Dto(s!));
        }).RequireAuthorization();

        app.MapGet("/vacaciones/bandeja", async (int? pagina, int? tamano, HttpContext http, ContextoInstitucionPeticion ctx,
            IAlcancePoblacion alcance, ISolicitudVacacionesRepositorio solicitudes, CancellationToken ct) =>
        {
            if (await ActorVacaciones(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            var designadas = await UnidadesAprobablesAsync(http, actor, inst, ct);
            var central = http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "vacaciones", "aprobar")
                ? await alcance.ResolverAsync(actor, inst, ct) : null;
            if (designadas.Count == 0 && central is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var (items, total) = await solicitudes.BandejaAsync(inst, designadas, central,
                Math.Max(pagina ?? 1, 1), Math.Clamp(tamano ?? 20, 1, 100), ct);
            return Results.Ok(new { items, total });
        }).RequireAuthorization();

        app.MapPost("/vacaciones/{id:long}/aprobar", (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudVacacionesRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct) =>
            Resolver(id, "vacaciones_solicitud_aprobada", conSeparacion: true, null, http, ctx, solicitudes, personas, alcance, ct,
                (s, actor, _) => { s.Estado = EstadoSolicitud.Aprobada; s.AprobadoPor = actor.Id; }))
            .RequireAuthorization();

        app.MapPost("/vacaciones/{id:long}/rechazar", (long id, MotivoRechazo? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudVacacionesRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct) =>
            Resolver(id, "vacaciones_solicitud_rechazada", conSeparacion: false, cuerpo?.Motivo, http, ctx, solicitudes, personas, alcance, ct,
                (s, _, motivo) => { s.Estado = EstadoSolicitud.Rechazada; s.Observacion = motivo; }, motivoObligatorio: true))
            .RequireAuthorization();

        app.MapPost("/vacaciones/{id:long}/cancelar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudVacacionesRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct) =>
        {
            if (await ActorVacaciones(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } s) return Results.NotFound();
            var propia = s.SolicitadoPor == actor.Id;
            if (!propia)
            {
                // RH/jefatura: expediente.editar con alcance sobre la persona (fuera de alcance no revela existencia: 404).
                if (!http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "expediente", "editar"))
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, s.PersonaId, personas, alcance, ct)) return Results.NotFound();
            }
            if (s.Estado != EstadoSolicitud.Solicitada)
                return Results.Conflict(new { error = $"Solo se puede cancelar una solicitud en estado Solicitada (estado actual: {s.Estado})." });
            s.Estado = EstadoSolicitud.Cancelada;
            s.FechaResolucion = DateTimeOffset.UtcNow;
            await solicitudes.ActualizarEstadoAsync(s, "vacaciones_solicitud_cancelada", actor.Id, ct);
            return Results.Ok(Dto(s));
        }).RequireAuthorization();
    }

    // NOTA de concurrencia: validar el estado y guardar no es atomico; dos resoluciones simultaneas de la misma solicitud
    // podrian pasar ambas la verificacion y gana la ultima escritura (misma brecha aceptada que en la verificacion de atestados).
    private static async Task<IResult> Resolver(long id, string accion, bool conSeparacion, string? motivo, HttpContext http,
        ContextoInstitucionPeticion ctx, ISolicitudVacacionesRepositorio solicitudes, IPersonaRepositorio personas,
        IAlcancePoblacion alcance, CancellationToken ct, Action<SolicitudVacaciones, Usuario, string?> mutar, bool motivoObligatorio = false)
    {
        if (await ActorVacaciones(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } s) return Results.NotFound();
        if (await personas.ObtenerAsync(inst, s.PersonaId, ct) is not { } persona) return Results.NotFound();
        if (!await EsElegibleAsync(http, actor, inst, persona, personas, alcance, ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (conSeparacion && actor.PersonaId is { } pid && pid == s.PersonaId)
            return Results.Conflict(new { error = "Separaci\u00f3n de deberes: no se puede aprobar la propia solicitud de vacaciones." });
        if (s.Estado != EstadoSolicitud.Solicitada)
            return Results.Conflict(new { error = $"Transici\u00f3n no permitida desde el estado {s.Estado}." });
        string? m = null;
        if (motivoObligatorio)
        {
            m = motivo?.Trim();
            if (string.IsNullOrEmpty(m) || m.Length > 1000) return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
        }
        mutar(s, actor, m);
        s.FechaResolucion = DateTimeOffset.UtcNow;
        await solicitudes.ActualizarEstadoAsync(s, accion, actor.Id, ct);
        return Results.Ok(Dto(s));
    }

    /// <summary>Actor autenticado de una institucion (null = 403). La elegibilidad concreta se evalua despues, por solicitud.</summary>
    private static async Task<Usuario?> ActorVacaciones(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null } && actor.InstitucionId == ctx.InstitucionId ? actor : null;
    }

    private static async Task<Usuario?> ActorConPermiso(HttpContext http, ContextoInstitucionPeticion ctx, string recurso, string accion, CancellationToken ct)
    {
        var actor = await ActorVacaciones(http, ctx, ct);
        return actor is not null && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, recurso, accion) ? actor : null;
    }

    /// <summary>
    /// Puede el actor resolver la solicitud de esta persona? (1) aprobador designado de la unidad de la persona o de un ancestro
    /// (no depende de la poblacion); o (2) respaldo central: vacaciones.aprobar Y la persona dentro de su alcance de poblacion.
    /// </summary>
    private static async Task<bool> EsElegibleAsync(HttpContext http, Usuario actor, long inst, Persona persona,
        IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct)
    {
        if (persona.UnidadId is { } unidadId)
        {
            var designadas = await http.RequestServices.GetRequiredService<IAprobadorVacacionesRepositorio>().UnidadesDeActorAsync(actor, inst, ct);
            if (designadas.Count > 0)
            {
                var arbol = await ArbolUnidadesAsync(http, inst, ct);
                if (arbol.TryGetValue(unidadId, out var unidad)
                    && (designadas.Contains(unidadId) || unidad.Ancestros().Any(a => designadas.Contains(a.Id)))) return true;
            }
        }
        return http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "vacaciones", "aprobar")
            && await AlcanceHelper.EnAlcanceAsync(actor, inst, persona.Id, personas, alcance, ct);
    }

    /// <summary>Unidades cuyas solicitudes puede ver como aprobador designado: cada unidad designada y todos sus descendientes.</summary>
    private static async Task<IReadOnlyCollection<long>> UnidadesAprobablesAsync(HttpContext http, Usuario actor, long inst, CancellationToken ct)
    {
        var designadas = await http.RequestServices.GetRequiredService<IAprobadorVacacionesRepositorio>().UnidadesDeActorAsync(actor, inst, ct);
        if (designadas.Count == 0) return [];
        var arbol = await ArbolUnidadesAsync(http, inst, ct);
        var resultado = new HashSet<long>();
        foreach (var w in designadas)
        {
            if (!arbol.TryGetValue(w, out var unidad)) continue;
            resultado.Add(w);
            foreach (var d in unidad.Descendientes()) resultado.Add(d.Id);
        }
        return resultado;
    }

    private static Task<IReadOnlySet<long>> UnidadesDeActorAsync(this IAprobadorVacacionesRepositorio repo, Usuario actor, long inst, CancellationToken ct) =>
        actor.PersonaId is { } personaId
            ? repo.UnidadesDePersonaAsync(inst, personaId, ct)
            : Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());

    /// <summary>Arbol de unidades de la institucion en memoria, con Padre e Hijos enlazados (una sola consulta).</summary>
    private static async Task<Dictionary<long, Unidad>> ArbolUnidadesAsync(HttpContext http, long inst, CancellationToken ct)
    {
        var db = http.RequestServices.GetRequiredService<Gente360DbContext>();
        var unidades = await db.Unidades.AsNoTracking().Where(u => u.InstitucionId == inst).ToListAsync(ct);
        var porId = unidades.ToDictionary(u => u.Id);
        foreach (var u in unidades) { u.Hijos.Clear(); u.Padre = null; }
        foreach (var u in unidades)
        {
            if (u.PadreId is { } p && porId.TryGetValue(p, out var padre)) { padre.Hijos.Add(u); u.Padre = padre; }
        }
        return porId;
    }

    /// <summary>
    /// Reglas de creacion de una solicitud, compartidas por la alta de RH/jefatura y el autoservicio /me/vacaciones:
    /// fechas obligatorias, rango valido (&lt; 366 dias), dias habiles &gt; 0, sin solape, con programa y dentro del saldo.
    /// Devuelve la solicitud ya persistida, o el resultado HTTP de error (400/409).
    /// </summary>
    internal static async Task<(SolicitudVacaciones? Solicitud, IResult? Error)> CrearSolicitudAsync(long inst, long personaId,
        SolicitudAlta a, long solicitadoPor, ISaldoVacacionesServicio saldos, ISolicitudVacacionesRepositorio solicitudes,
        IFeriadoRepositorio feriados, IReloj reloj, CancellationToken ct)
    {
        if (a.FechaDesde is not { } desde) return (null, Invalido("fechaDesde", "La fecha de inicio es obligatoria."));
        if (a.FechaHasta is not { } hasta) return (null, Invalido("fechaHasta", "La fecha de fin es obligatoria."));
        if (hasta < desde) return (null, Invalido("fechaHasta", "La fecha de fin no puede ser anterior a la de inicio."));
        if (hasta.DayNumber - desde.DayNumber >= MaxDiasPeriodo) return (null, Invalido("fechaHasta", "El per\u00edodo no puede exceder un a\u00f1o."));

        var dias = CalendarioHabil.DiasHabiles(desde, hasta, await feriados.FechasActivasAsync(inst, desde.Year, hasta.Year, ct));
        if (dias == 0) return (null, Invalido("fechaDesde", "El per\u00edodo no tiene d\u00edas h\u00e1biles."));
        if (await solicitudes.SolapaAsync(inst, personaId, desde, hasta, null, ct))
            return (null, Results.Conflict(new { error = "Ya existe una solicitud de vacaciones que se traslapa con ese per\u00edodo." }));
        var saldo = await saldos.CalcularAsync(inst, personaId, reloj.HoyCR(), ct);
        if (!saldo.TienePrograma) return (null, Results.Conflict(new { error = "La persona no tiene programa de vacaciones asignado." }));
        if (dias > saldo.Disponible) return (null, Results.Conflict(new { error = "La solicitud excede el saldo disponible." }));

        var s = new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = personaId, FechaDesde = desde, FechaHasta = hasta, DiasHabiles = dias,
            Estado = EstadoSolicitud.Solicitada, SolicitadoPor = solicitadoPor, FechaCreacion = DateTimeOffset.UtcNow,
        };
        await solicitudes.CrearAsync(s, solicitadoPor, ct);
        return (s, null);
    }

    internal static SolicitudDto Dto(SolicitudVacaciones s) => new(s.Id, s.PersonaId, s.FechaDesde, s.FechaHasta, s.DiasHabiles,
        s.Estado.ToString(), s.Observacion, s.SolicitadoPor, s.AprobadoPor, s.FechaResolucion, s.FechaCreacion);

    internal static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
