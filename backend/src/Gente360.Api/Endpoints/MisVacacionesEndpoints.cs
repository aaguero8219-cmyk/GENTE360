using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de vacaciones: el funcionario consulta su saldo, solicita y cancela las suyas.
/// Sin permiso extra: la autoridad es el enlace usuario-persona (Usuario.PersonaId). Las reglas de creacion
/// son las mismas de la alta de RH (<see cref="VacacionesEndpoints.CrearSolicitudAsync"/>).
/// </summary>
public static class MisVacacionesEndpoints
{
    public static void MapMisVacaciones(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/vacaciones").RequireAuthorization();

        g.MapGet("/saldo", async (HttpContext http, ContextoInstitucionPeticion ctx, ISaldoVacacionesServicio saldos,
            ISolicitudVacacionesRepositorio solicitudes, IReloj reloj, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var s = await saldos.CalcularAsync(p.Inst, p.PersonaId, reloj.HoyCR(), ct);
            var lista = await VacacionesEndpoints.ListaDtoAsync(solicitudes, p.Inst, p.PersonaId, ct);
            return Results.Ok(new VacacionesEndpoints.SaldoDto(s.Periodos, s.TotalDisponible, await solicitudes.ReservadoAsync(p.Inst, p.PersonaId, ct), s.TienePrograma, lista));
        });

        g.MapGet("/", async (HttpContext http, ContextoInstitucionPeticion ctx, ISolicitudVacacionesRepositorio solicitudes, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok(await VacacionesEndpoints.ListaDtoAsync(solicitudes, p.Inst, p.PersonaId, ct));
        });

        g.MapPost("/", async (VacacionesEndpoints.SolicitudAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            ISaldoVacacionesServicio saldos, ISolicitudVacacionesRepositorio solicitudes, IFeriadoRepositorio feriados,
            IReloj reloj, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var (s, error) = await VacacionesEndpoints.CrearSolicitudAsync(p.Inst, p.PersonaId, a, p.ActorId, saldos, solicitudes, feriados, reloj, ct);
            return error ?? Results.Created("/me/vacaciones/saldo", await VacacionesEndpoints.DtoConDiasAsync(solicitudes, p.Inst, s!, ct));
        });

        g.MapPost("/{madreId:long}/reintegro", async (long madreId, VacacionesEndpoints.ReintegroAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudVacacionesRepositorio solicitudes, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var (s, error) = await VacacionesEndpoints.CrearReintegroAsync(p.Inst, p.PersonaId, madreId, a, p.ActorId, solicitudes, ct);
            return error ?? Results.Created("/me/vacaciones/saldo", await VacacionesEndpoints.DtoConDiasAsync(solicitudes, p.Inst, s!, ct));
        });

        g.MapPost("/{id:long}/cancelar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudVacacionesRepositorio solicitudes, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            // Una solicitud ajena no revela su existencia: 404.
            if (await solicitudes.ObtenerAsync(p.Inst, id, ct) is not { } s || s.PersonaId != p.PersonaId) return Results.NotFound();
            if (s.ProcesoColectivoId is not null)
                return Results.Conflict(new { error = "Las boletas de un proceso colectivo se resuelven desde el proceso." });
            if (s.Estado != EstadoSolicitud.Solicitada)
                return Results.Conflict(new { error = $"Solo se puede cancelar una solicitud en estado Solicitada (estado actual: {s.Estado})." });
            s.Estado = EstadoSolicitud.Cancelada;
            s.FechaResolucion = DateTimeOffset.UtcNow;
            await solicitudes.AnularMovimientosAsync(p.Inst, s.Id, "vacaciones_solicitud_cancelada", p.ActorId, ct);
            return Results.Ok(await VacacionesEndpoints.DtoConDiasAsync(solicitudes, p.Inst, s, ct));
        });
    }

    private readonly record struct Contexto(long Inst, long PersonaId, long ActorId, IResult? Error);

    /// <summary>Resuelve institucion y persona ligada del actor. Error: 403 sin institucion/actor; 409 sin persona ligada.</summary>
    private static async Task<Contexto> Propia(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Err(Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Err(Results.StatusCode(StatusCodes.Status403Forbidden));
        if (actor.PersonaId is not { } personaId)
            return Err(Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." }));
        return new Contexto(inst, personaId, actor.Id, null);
    }

    private static Contexto Err(IResult r) => new(0, 0, 0, r);
}
