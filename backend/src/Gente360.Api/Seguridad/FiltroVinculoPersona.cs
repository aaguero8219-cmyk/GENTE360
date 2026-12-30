using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Seguridad;

/// <summary>
/// Inc 33.2 (R11): Mi planilla solo se abre con el vinculo usuario-persona confirmado por una custodia de planilla
/// (persona_id igual a persona_confirmada_id). Cambiar la persona, restablecer la clave o reactivar la cuenta deja el
/// vinculo sin confirmar (trigger usuario_vinculo_sin_confirmar).
/// </summary>
public static class FiltroVinculoPersona
{
    public const string ErrorNoConfirmado = "vinculo_no_confirmado";
    public const string MensajeNoConfirmado = "Su usuario a\u00fan no est\u00e1 confirmado para planilla; consulte a Recursos Humanos.";

    /// <summary>403 { error = "vinculo_no_confirmado", mensaje }: el filtro y los endpoints responden lo mismo.</summary>
    public static IResult NoConfirmado() =>
        Results.Json(new { error = ErrorNoConfirmado, mensaje = MensajeNoConfirmado }, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>Vinculo confirmado: persona ligada y confirmada por una custodia para esa misma persona.</summary>
    public static bool Confirmado(Usuario actor) => actor.PersonaId is { } p && actor.PersonaConfirmadaId == p;

    /// <summary>
    /// Filtro de grupo; va DESPUES de RequiereModulo. Sin institucion, usuario inactivo o de otra institucion: 403 sin
    /// detalle. Sin persona ligada deja pasar (el endpoint responde su 409 de siempre); con persona y vinculo sin confirmar:
    /// 403 vinculo_no_confirmado.
    /// </summary>
    public static RouteGroupBuilder RequiereVinculoPersonaConfirmado(this RouteGroupBuilder g) =>
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (http.RequestServices.GetRequiredService<ContextoInstitucionPeticion>().InstitucionId is not { } inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, http.RequestAborted);
            if (actor is not { Activo: true } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not null && !Confirmado(actor)) return NoConfirmado();
            return await next(ctx);
        });
}
