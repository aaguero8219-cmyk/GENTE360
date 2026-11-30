using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de permisos y licencias (la lista propia va en /solicitudes porque GET /me/permisos ya devuelve los permisos de seguridad del usuario): el funcionario consulta sus saldos, solicita y cancela los suyos.
/// Sin permiso extra: la autoridad es el enlace usuario-persona (Usuario.PersonaId). Las reglas de creacion
/// son las mismas de la alta de RH (<see cref="PermisosEndpoints.CrearSolicitudPermisoAsync"/>).
/// </summary>
public static class MisPermisosEndpoints
{
    public static void MapMisPermisos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/permisos").RequireAuthorization();

        g.MapGet("/saldos", async (int? anio, HttpContext http, ContextoInstitucionPeticion ctx, ITipoPermisoRepositorio tipos,
            ISaldoPermisosServicio saldos, IReloj reloj, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var a = anio ?? reloj.HoyCR().Year;
            var lista = new List<PermisosEndpoints.SaldoTipoDto>();
            foreach (var t in await tipos.ListarAsync(p.Inst, true, ct))
            {
                var s = await saldos.CalcularAsync(p.Inst, p.PersonaId, t.Id, a, ct);
                lista.Add(new PermisosEndpoints.SaldoTipoDto(t.Id, t.Nombre, t.Codigo, t.ConGoce, s.Unidad.ToString(), s.Tope, s.Consumido, s.Disponible, s.TieneTope));
            }
            return Results.Ok(lista);
        });

        g.MapGet("/solicitudes", async (HttpContext http, ContextoInstitucionPeticion ctx, ISolicitudPermisoRepositorio solicitudes, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok((await solicitudes.ListarDePersonaAsync(p.Inst, p.PersonaId, ct)).Select(PermisosEndpoints.Dto).ToList());
        });

        g.MapPost("/", async (PermisosEndpoints.SolicitudPermisoAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            ITipoPermisoRepositorio tipos, ISolicitudPermisoRepositorio solicitudes, ISaldoPermisosServicio saldos,
            IFeriadoRepositorio feriados, IReloj reloj, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var (s, error) = await PermisosEndpoints.CrearSolicitudPermisoAsync(p.Inst, p.PersonaId, p.ActorId, a, tipos, solicitudes, saldos, feriados, reloj, ct);
            return error ?? Results.Created("/me/permisos/solicitudes",PermisosEndpoints.Dto(s!));
        });

        g.MapPost("/{id:long}/cancelar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudPermisoRepositorio solicitudes, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            // Una solicitud ajena no revela su existencia: 404.
            if (await solicitudes.ObtenerAsync(p.Inst, id, ct) is not { } s || s.PersonaId != p.PersonaId) return Results.NotFound();
            if (s.Estado is not (EstadoSolicitudPermiso.Solicitada or EstadoSolicitudPermiso.Aprobada))
                return Results.Conflict(new { error = $"Solo se puede cancelar una solicitud Solicitada o Aprobada (estado actual: {s.Estado})." });
            s.Estado = EstadoSolicitudPermiso.Cancelada;
            s.ResueltoPor = p.ActorId;
            s.FechaResolucion = DateTimeOffset.UtcNow;
            // Igual que la cancelacion de RH: elimina el periodo no computable ligado en la misma transaccion.
            await solicitudes.ResolverAsync(s, "permiso_solicitud_cancelada", p.ActorId, null, eliminarPeriodoLigado: true, ct);
            return Results.Ok(PermisosEndpoints.Dto(s));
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
