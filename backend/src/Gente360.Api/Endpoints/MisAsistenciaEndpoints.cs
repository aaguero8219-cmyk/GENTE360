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
    public sealed record MarcaAlta(TipoMarca Tipo, OrigenMarca Origen);

    public sealed record MarcaDto(long Id, long PersonaId, DateOnly Fecha, DateTimeOffset Momento, TipoMarca Tipo, OrigenMarca Origen);

    public static void MapMisAsistencia(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/asistencia").RequireAuthorization();

        g.MapPost("/marcas", async (MarcaAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IMarcaRepositorio marcas, IReloj reloj, CancellationToken ct) =>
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

            var m = await marcas.RegistrarAsync(inst, new Marca
            {
                PersonaId = personaId,
                Fecha = reloj.HoyCR(),
                Momento = DateTimeOffset.UtcNow,
                Tipo = a.Tipo,
                Origen = a.Origen,
                CreadoPor = actor.Id.ToString(),
            }, ct);
            return Results.Ok(new MarcaDto(m.Id, m.PersonaId, m.Fecha, m.Momento, m.Tipo, m.Origen));
        });
    }
}
