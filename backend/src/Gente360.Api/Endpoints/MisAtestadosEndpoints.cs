using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de atestados: el funcionario registra los suyos (nacen Pendiente, CreadoPor = el propio usuario) y atiende
/// la subsanacion (editar y reenviar) solo de los que el mismo creo. Sin permiso extra: la autoridad es el enlace
/// usuario-persona (Usuario.PersonaId). Reutiliza la validacion/mapeo por tipo y las transiciones de <see cref="AtestadosEndpoints"/>.
/// </summary>
public static class MisAtestadosEndpoints
{
    public static void MapMisAtestados(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/atestados").RequireAuthorization();

        g.MapGet("", async (HttpContext http, ContextoInstitucionPeticion ctx, IAtestadoRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok(AtestadosEndpoints.Listado(await repo.ListarAsync(p.Inst, p.PersonaId, ct)));
        });

        g.MapPost("/{tipo}", async (string tipo, AtestadosEndpoints.AtestadoAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var (x, error, dto) = AtestadosEndpoints.Construir(tipo, p.PersonaId, a);
            if (error is not null) return error;
            return await AtestadosEndpoints.Guardar(repo, p.Inst, usuario, x!, dto!, ct);
        });

        g.MapPut("/{tipo}/{aid:long}", async (string tipo, long aid, AtestadosEndpoints.AtestadoAlta a, HttpContext http,
            ContextoInstitucionPeticion ctx, IAtestadoRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var (atestado, rechazo) = await Propio(p, tipo, aid, repo, ct);
            if (rechazo is not null) return rechazo;
            var (nuevo, error, _) = AtestadosEndpoints.Construir(tipo, p.PersonaId, a);
            if (error is not null) return error;
            if (!await repo.CatalogoValidoAsync(nuevo!, ct))
                return AtestadosEndpoints.Invalido("catalogo", "El nivel acad\u00e9mico, la instituci\u00f3n educativa o el pa\u00eds no existen en el cat\u00e1logo.");
            AtestadosEndpoints.Aplicar(atestado!, nuevo!);
            await repo.ActualizarAsync(atestado!, "atestado_editado", p.ActorId,
                $"{{\"personaId\":{atestado!.PersonaId},\"estado\":\"{atestado.EstadoVerificacion}\"}}", ct);
            return Results.NoContent();
        });

        g.MapPost("/{tipo}/{aid:long}/reenviar", async (string tipo, long aid, HttpContext http, ContextoInstitucionPeticion ctx,
            IAtestadoRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propia(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var (atestado, rechazo) = await Propio(p, tipo, aid, repo, ct);
            if (rechazo is not null) return rechazo;
            atestado!.EstadoVerificacion = EstadoVerificacion.Pendiente; atestado.Observacion = null; atestado.EnRevisionPor = null;
            await repo.ActualizarAsync(atestado, "atestado_reenviado", p.ActorId,
                $"{{\"personaId\":{atestado.PersonaId},\"estado\":\"Pendiente\"}}", ct);
            return Results.NoContent();
        });
    }

    /// <summary>
    /// Atestado que el funcionario puede subsanar: de su persona, creado por el y en RequiereSubsanacion.
    /// Ajeno o no creado por el = 404 (no revela existencia); otro estado = 409.
    /// </summary>
    private static async Task<(Atestado? Atestado, IResult? Rechazo)> Propio(Contexto p, string tipo, long aid, IAtestadoRepositorio repo, CancellationToken ct)
    {
        if (await repo.ObtenerAsync(p.Inst, tipo, aid, ct) is not { } atestado
            || atestado.PersonaId != p.PersonaId || atestado.CreadoPor != p.ActorId) return (null, Results.NotFound());
        if (atestado.EstadoVerificacion != EstadoVerificacion.RequiereSubsanacion)
            return (null, Results.Conflict(new { error = $"Solo se puede atender un atestado en subsanaci\u00f3n (estado actual: {atestado.EstadoVerificacion})." }));
        return (atestado, null);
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
