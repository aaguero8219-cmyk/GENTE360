using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Actualizaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Actualizacion de datos, lado RH: bandeja, aprobar (aplica los cambios a la persona) y rechazar.
/// Permiso <c>actualizacion.aprobar</c> + alcance de poblacion; separacion de deberes al aprobar.
/// </summary>
public static class ActualizacionesEndpoints
{
    public sealed record MotivoRechazo(string? Motivo);

    public static void MapActualizaciones(this IEndpointRouteBuilder app)
    {
        app.MapGet("/actualizaciones/bandeja", async (int? pagina, int? tamano, HttpContext http, ContextoInstitucionPeticion ctx,
            IAlcancePoblacion alcance, IPersonaRepositorio personas, ISolicitudActualizacionRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            var central = await alcance.ResolverAsync(actor, inst, ct);
            var (lista, total) = await repo.BandejaAsync(inst, central, Math.Max(pagina ?? 1, 1), Math.Clamp(tamano ?? 20, 1, 100), ct);
            var items = new List<object>();
            foreach (var s in lista)
            {
                var p = await personas.ObtenerAsync(inst, s.PersonaId, ct);
                var nombre = p is null ? null : string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x)));
                items.Add(new { solicitud = MisActualizacionesEndpoints.Dto(s), persona = new { id = s.PersonaId, nombre } });
            }
            return Results.Ok(new { items, total });
        }).RequireAuthorization();

        app.MapPost("/actualizaciones/{id:long}/aprobar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IAlcancePoblacion alcance, IPersonaRepositorio personas, ISolicitudActualizacionRepositorio repo, IVerificadorStepUp stepUp, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await repo.ObtenerAsync(inst, id, ct) is not { } s
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, s.PersonaId, personas, alcance, ct)) return Results.NotFound();
            if (actor.PersonaId is { } pid && pid == s.PersonaId)
                return Results.Conflict(new { error = "No puede aprobar su propia solicitud." });
            if (s.Estado != EstadoSolicitudActualizacion.Solicitada)
                return Results.Conflict(new { error = $"Transici\u00f3n no permitida desde el estado {s.Estado}." });
            if (await stepUp.VerificarAsync(http, actor, inst, "actualizacion", id, ct) is { } errStepUp) return errStepUp;

            // NOTA de concurrencia: aplicar y resolver son dos llamadas (no una sola transaccion). Se aplica primero para que
            // un fallo deje la solicitud aun aprobable; dos aprobaciones simultaneas pasan ambas la verificacion de estado
            // (misma brecha aceptada en PermisosEndpoints).
            var cambios = JsonSerializer.Deserialize<CambiosDatos>(s.CambiosJson);
            if (cambios is null) return Results.UnprocessableEntity(new { error = "La solicitud no contiene cambios v\u00e1lidos." });
            try
            {
                await personas.ActualizarDatosAsync(inst, s.PersonaId, cambios, actor.Id, ct);
            }
            catch (IdentificacionDuplicadaException)
            {
                // La identificacion resultante ya es de otra persona: la persona quedo intacta y la solicitud sigue
                // Solicitada (no se llamo ResolverAsync), asi RH la rechaza o el funcionario la corrige.
                return Results.Conflict(new { error = "La identificaci\u00f3n ya pertenece a otra persona." });
            }
            s.Estado = EstadoSolicitudActualizacion.Aprobada;
            await repo.ResolverAsync(s, "actualizacion_aprobada", actor.Id, ct);
            return Results.Ok(MisActualizacionesEndpoints.Dto(s));
        }).RequireAuthorization();

        app.MapPost("/actualizaciones/{id:long}/rechazar", async (long id, MotivoRechazo? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            IAlcancePoblacion alcance, IPersonaRepositorio personas, ISolicitudActualizacionRepositorio repo, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await repo.ObtenerAsync(inst, id, ct) is not { } s
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, s.PersonaId, personas, alcance, ct)) return Results.NotFound();
            if (s.Estado != EstadoSolicitudActualizacion.Solicitada)
                return Results.Conflict(new { error = $"Transici\u00f3n no permitida desde el estado {s.Estado}." });
            var m = cuerpo?.Motivo?.Trim();
            if (string.IsNullOrEmpty(m) || m.Length > 1000)
                return MisActualizacionesEndpoints.Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
            s.Estado = EstadoSolicitudActualizacion.Rechazada;
            s.MotivoResolucion = m;
            await repo.ResolverAsync(s, "actualizacion_rechazada", actor.Id, ct);
            return Results.Ok(MisActualizacionesEndpoints.Dto(s));
        }).RequireAuthorization();
    }

    private static async Task<Usuario?> ActorConPermiso(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != ctx.InstitucionId) return null;
        return http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "actualizacion", "aprobar") ? actor : null;
    }
}
