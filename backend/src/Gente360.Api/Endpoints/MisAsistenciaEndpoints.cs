using Microsoft.EntityFrameworkCore;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de asistencia: el funcionario registra sus propias marcas. La persona se deriva del actor
/// autenticado (Usuario.PersonaId), nunca del cuerpo de la peticion. Exige el permiso asistencia.marcar.
/// </summary>
public static class MisAsistenciaEndpoints
{
    public sealed record MarcaAlta(TipoMarca Tipo, OrigenMarca Origen, double? Latitud = null, double? Longitud = null, int? ExactitudMetros = null);

    public sealed record MarcaDto(long Id, long PersonaId, DateOnly Fecha, DateTimeOffset Momento, TipoMarca Tipo, OrigenMarca Origen);

    public sealed record MiAsistenciaDto(IReadOnlyList<ResultadoDia> Dias, IReadOnlyList<MarcaDto> Marcas);

    public sealed record SolicitudAlta(TipoSolicitudAsistencia Tipo, DateOnly Fecha, TimeOnly? HoraEntradaPropuesta,
        TimeOnly? HoraSalidaPropuesta, string? Motivo);

    public sealed record SolicitudDto(long Id, long PersonaId, DateOnly Fecha, TipoSolicitudAsistencia Tipo,
        TimeOnly? HoraEntradaPropuesta, TimeOnly? HoraSalidaPropuesta, string Motivo, EstadoSolicitudAsistencia Estado,
        string? ResueltoPor, DateTimeOffset? FechaResolucion, string? MotivoResolucion);

    private static SolicitudDto Dto(SolicitudAsistencia s) => new(s.Id, s.PersonaId, s.Fecha, s.Tipo,
        s.HoraEntradaPropuesta, s.HoraSalidaPropuesta, s.Motivo, s.Estado, s.ResueltoPor, s.FechaResolucion, s.MotivoResolucion);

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
            return Results.Ok(new MarcaDto(m.Id, m.PersonaId, m.Fecha, m.Momento, m.Tipo, m.Origen));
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
                    .Select(m => new MarcaDto(m.Id, m.PersonaId, m.Fecha, m.Momento, m.Tipo, m.Origen)));
            return Results.Ok(new MiAsistenciaDto(dias, lista));
        });

        g.MapPost("/solicitudes", async (SolicitudAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, CancellationToken ct) =>
        {
            var (inst, actorId, personaId, error) = await ActorAsync(http, ctx, ct);
            if (error is not null) return error;
            if (!Enum.IsDefined(a.Tipo)) return Results.BadRequest(new { error = "Tipo de solicitud inv\u00e1lido." });
            if (string.IsNullOrWhiteSpace(a.Motivo)) return Results.BadRequest(new { error = "El motivo es obligatorio." });
            if (a.Tipo == TipoSolicitudAsistencia.CorreccionMarca
                && a.HoraEntradaPropuesta is null && a.HoraSalidaPropuesta is null)
                return Results.BadRequest(new { error = "Una correcci\u00f3n requiere al menos una hora propuesta (entrada o salida)." });
            if (a.HoraEntradaPropuesta is { } he && a.HoraSalidaPropuesta is { } hs && hs <= he)
                return Results.BadRequest(new { error = "La hora de salida debe ser posterior a la de entrada." });

            var s = await solicitudes.CrearAsync(inst, new SolicitudAsistencia
            {
                PersonaId = personaId,
                Fecha = a.Fecha,
                Tipo = a.Tipo,
                HoraEntradaPropuesta = a.HoraEntradaPropuesta,
                HoraSalidaPropuesta = a.HoraSalidaPropuesta,
                Motivo = a.Motivo.Trim(),
                Estado = EstadoSolicitudAsistencia.Solicitada,
                SolicitadoPor = actorId.ToString(),
            }, actorId, ct);
            return Results.Ok(Dto(s));
        });

        g.MapGet("/solicitudes", async (HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, CancellationToken ct) =>
        {
            var (inst, _, personaId, error) = await ActorAsync(http, ctx, ct);
            if (error is not null) return error;
            return Results.Ok((await solicitudes.DePersonaAsync(inst, personaId, ct)).Select(Dto));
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
    }
}
