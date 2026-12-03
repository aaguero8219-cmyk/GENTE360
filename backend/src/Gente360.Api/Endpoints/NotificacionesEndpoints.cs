using Gente360.Api.Seguridad;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.Extensions.Options;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de notificaciones in-app y suscripciones Web Push. Todo es del USUARIO autenticado (no de la persona):
/// no exige enlace a un funcionario. Sin permiso extra; la autoridad es el propio token. Un id ajeno responde 404.
/// </summary>
public static class NotificacionesEndpoints
{
    public sealed record NotificacionDto(long Id, string Tipo, string Severidad, string Titulo, string Cuerpo, string Ruta,
        bool Leida, DateTimeOffset FechaCreacion, string? EntidadTipo, string? EntidadId);

    public sealed record PaginaDto(IReadOnlyList<NotificacionDto> Items, int Total, int Pagina, int Tamano);

    public sealed record SuscripcionAlta(string? Endpoint, string? ClaveP256dh, string? ClaveAuth, string? Agente);

    public sealed record SuscripcionBaja(string? Endpoint);

    private const int TamanoMaximo = 100;

    public static void MapNotificaciones(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me").RequireAuthorization();

        g.MapGet("/notificaciones", async (HttpContext http, ContextoInstitucionPeticion ctx, INotificacionRepositorio repo,
            bool? soloNoLeidas, int? pagina, int? tamano, CancellationToken ct) =>
        {
            var p = await Propio(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            var pag = Math.Max(pagina ?? 1, 1);
            var tam = Math.Clamp(tamano ?? 20, 1, TamanoMaximo);
            var (items, total) = await repo.MiasAsync(p.Inst, p.UsuarioId, soloNoLeidas ?? false, pag, tam, ct);
            return Results.Ok(new PaginaDto(items.Select(Dto).ToList(), total, pag, tam));
        });

        g.MapGet("/notificaciones/conteo", async (HttpContext http, ContextoInstitucionPeticion ctx, INotificacionRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propio(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok(new { noLeidas = await repo.ConteoNoLeidasAsync(p.Inst, p.UsuarioId, ct) });
        });

        g.MapPost("/notificaciones/{id:long}/leida", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            INotificacionRepositorio repo, TimeProvider reloj, CancellationToken ct) =>
        {
            var p = await Propio(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            // Ajena o de otra institucion: no revela su existencia.
            return await repo.MarcarLeidaAsync(p.Inst, p.UsuarioId, id, reloj.GetUtcNow(), ct) ? Results.NoContent() : Results.NotFound();
        });

        g.MapPost("/notificaciones/leer-todas", async (HttpContext http, ContextoInstitucionPeticion ctx,
            INotificacionRepositorio repo, TimeProvider reloj, CancellationToken ct) =>
        {
            var p = await Propio(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            return Results.Ok(new { marcadas = await repo.LeerTodasAsync(p.Inst, p.UsuarioId, reloj.GetUtcNow(), ct) });
        });

        g.MapGet("/push/clave-publica", async (HttpContext http, ContextoInstitucionPeticion ctx, IOptions<VapidOpciones> vapid, CancellationToken ct) =>
        {
            var p = await Propio(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            // Sin VAPID configurado el push no esta disponible: 204 (el cliente simplemente no ofrece activarlo).
            return vapid.Value.Configurado ? Results.Ok(new { clavePublica = vapid.Value.ClavePublica }) : Results.NoContent();
        });

        g.MapPost("/push/suscripcion", async (SuscripcionAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            ISuscripcionPushRepositorio repo, TimeProvider reloj, CancellationToken ct) =>
        {
            var p = await Propio(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (string.IsNullOrWhiteSpace(a.Endpoint) || string.IsNullOrWhiteSpace(a.ClaveP256dh) || string.IsNullOrWhiteSpace(a.ClaveAuth))
                return Results.BadRequest(new { error = "Endpoint, claveP256dh y claveAuth son obligatorios." });
            var endpoint = a.Endpoint.Trim();
            // Un endpoint absurdamente largo se rechaza (nunca llega a la base); el agente se recorta a lo que cabe (varchar(200)).
            if (endpoint.Length > 2048)
                return Results.BadRequest(new { error = "El endpoint excede la longitud m\u00e1xima permitida (2048 caracteres)." });
            var agente = a.Agente?.Trim();
            if (agente is { Length: > 200 }) agente = agente[..200];
            await repo.GuardarAsync(p.Inst, new SuscripcionPush
            {
                InstitucionId = p.Inst, UsuarioId = p.UsuarioId, Endpoint = endpoint,
                ClaveP256dh = a.ClaveP256dh.Trim(), ClaveAuth = a.ClaveAuth.Trim(), Agente = agente,
                Activa = true, FechaCreacion = reloj.GetUtcNow(),
            }, ct);
            return Results.NoContent();
        });

        g.MapDelete("/push/suscripcion", async ([Microsoft.AspNetCore.Mvc.FromBody] SuscripcionBaja b, HttpContext http, ContextoInstitucionPeticion ctx,
            ISuscripcionPushRepositorio repo, CancellationToken ct) =>
        {
            var p = await Propio(http, ctx, ct);
            if (p.Error is { } fallo) return fallo;
            if (string.IsNullOrWhiteSpace(b.Endpoint)) return Results.BadRequest(new { error = "Endpoint es obligatorio." });
            await repo.DesactivarAsync(p.Inst, p.UsuarioId, b.Endpoint.Trim(), ct);
            return Results.NoContent();
        });
    }

    private static NotificacionDto Dto(Notificacion n) => new(n.Id, n.Tipo, n.Severidad.ToString(), n.Titulo, n.Cuerpo, n.Ruta,
        n.Leida, n.FechaCreacion, n.EntidadTipo, n.EntidadId);

    private readonly record struct Contexto(long Inst, long UsuarioId, IResult? Error);

    /// <summary>Resuelve institucion y usuario del token. 403 sin institucion/actor; NO exige persona ligada.</summary>
    private static async Task<Contexto> Propio(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return new(0, 0, Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
            return new(0, 0, Results.StatusCode(StatusCodes.Status403Forbidden));
        return new(inst, actor.Id, null);
    }
}
