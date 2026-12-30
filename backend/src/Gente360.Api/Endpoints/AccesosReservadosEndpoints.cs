using Gente360.Api.Seguridad;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Custodia de accesos reservados (planilla): la persona custodia ve los accesos por confirmar, los confirma (con
/// reautenticacion) o los revoca. Se autoriza por custodia vigente y apta (servicio), NUNCA por bypass de administracion
/// ni de plataforma: sin institucion en la sesion responde 403. Ser custodia no da acceso al recurso.
/// </summary>
public static class AccesosReservadosEndpoints
{
    /// <param name="Verificado">La persona custodia declara que verifico con la persona usuaria que ella misma cambio su clave e ingreso.</param>
    public sealed record ConfirmarAcceso(long UsuarioId, string Accion, bool Verificado = false);
    /// <param name="Verificado">La persona custodia declara que verifico con la persona que la cuenta le pertenece.</param>
    public sealed record ConfirmarVinculo(bool Verificado = false);
    public sealed record RevocarAcceso(long UsuarioId, string? Accion, string? Motivo);
    public sealed record ListaAccesos(IReadOnlyList<AccesoPorConfirmar> Pendientes, IReadOnlyList<AccesoRegistrado> Registrados);

    public static void MapAccesosReservados(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/accesos-reservados/{recurso}").RequireAuthorization();

        g.MapGet("/", async (string recurso, HttpContext http, IContextoInstitucion ctx, ICustodiaAccesos custodia, CancellationToken ct) =>
        {
            if (!RecursosReservados.Es(recurso)) return Results.NotFound();
            if (await CustodioApto(http, ctx, custodia, recurso, ct) is not { } c) return Results.StatusCode(StatusCodes.Status403Forbidden);
            return Results.Ok(new ListaAccesos(await custodia.PendientesAsync(c.Inst, recurso, ct),
                await custodia.RegistradosAsync(c.Inst, recurso, ct)));
        });

        g.MapPost("/confirmar", async (string recurso, ConfirmarAcceso cuerpo, HttpContext http, IContextoInstitucion ctx,
            ICustodiaAccesos custodia, IVerificadorStepUp stepUp, CancellationToken ct) =>
        {
            if (!RecursosReservados.Es(recurso)) return Results.NotFound();
            if (await CustodioApto(http, ctx, custodia, recurso, ct) is not { } c) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var accion = (cuerpo.Accion ?? "").Trim();
            if (accion.Length == 0) return Results.BadRequest(new { error = "La acci\u00f3n es obligatoria." });
            if (cuerpo.UsuarioId == c.Actor.Id)
                return Results.Json(new { error = "Nadie confirma su propio acceso." }, statusCode: StatusCodes.Status403Forbidden);
            if (!cuerpo.Verificado)
                return Results.BadRequest(new { error =
                    "Debe declarar que verific\u00f3 con la persona que ella misma cambi\u00f3 su clave e ingres\u00f3." });

            if (await stepUp.VerificarAsync(http, c.Actor, c.Inst, "acceso_reservado", cuerpo.UsuarioId, ct) is { } fallo) return fallo;

            return await custodia.ConfirmarAsync(c.Inst, c.Actor.Id, cuerpo.UsuarioId, recurso, accion, cuerpo.Verificado, ct) switch
            {
                ResultadoConfirmacion.Confirmado => Results.NoContent(),
                ResultadoConfirmacion.UsuarioInactivo => Results.NotFound(),
                ResultadoConfirmacion.SinPermisoEnRol => Results.Conflict(new { error = "Ning\u00fan rol activo del usuario otorga ese permiso." }),
                ResultadoConfirmacion.ClaveTemporal => Results.Conflict(new { error =
                    "La persona a\u00fan usa una clave temporal: debe cambiarla antes de confirmar el acceso." }),
                ResultadoConfirmacion.DestinoEsCustodio => Results.Conflict(new { error =
                    "La persona es custodia de este recurso: quien custodia no puede recibir ese acceso." }),
                ResultadoConfirmacion.EsPropio => Results.Json(new { error = "Nadie confirma su propio acceso." }, statusCode: StatusCodes.Status403Forbidden),
                _ => Results.StatusCode(StatusCodes.Status403Forbidden),
            };
        });

        // Vinculo usuario-persona (Inc 33.2, R11): solo existe para planilla; Mi planilla (/planillas/mi-planilla) exige que este confirmado.
        g.MapGet("/vinculos", async (string recurso, HttpContext http, IContextoInstitucion ctx, ICustodiaAccesos custodia, CancellationToken ct) =>
        {
            if (recurso != RecursosReservados.Planilla) return Results.NotFound();
            if (await CustodioApto(http, ctx, custodia, recurso, ct) is not { } c) return Results.StatusCode(StatusCodes.Status403Forbidden);
            return Results.Ok(await custodia.VinculosPorConfirmarAsync(c.Inst, ct));
        });

        g.MapPost("/vinculos/{usuarioId:long}/confirmar", async (string recurso, long usuarioId, ConfirmarVinculo cuerpo, HttpContext http,
            IContextoInstitucion ctx, ICustodiaAccesos custodia, IVerificadorStepUp stepUp, CancellationToken ct) =>
        {
            if (recurso != RecursosReservados.Planilla) return Results.NotFound();
            if (await CustodioApto(http, ctx, custodia, recurso, ct) is not { } c) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (usuarioId == c.Actor.Id)
                return Results.Json(new { error = "Nadie confirma su propio v\u00ednculo." }, statusCode: StatusCodes.Status403Forbidden);
            if (!cuerpo.Verificado)
                return Results.BadRequest(new { error =
                    "Debe declarar que verific\u00f3 con la persona que la cuenta le pertenece." });

            if (await stepUp.VerificarAsync(http, c.Actor, c.Inst, "vinculo_persona", usuarioId, ct) is { } fallo) return fallo;

            return await custodia.ConfirmarVinculoAsync(c.Inst, c.Actor.Id, usuarioId, cuerpo.Verificado, ct) switch
            {
                ResultadoConfirmacion.Confirmado => Results.NoContent(),
                ResultadoConfirmacion.UsuarioInactivo => Results.NotFound(),
                ResultadoConfirmacion.ClaveTemporal => Results.Conflict(new { error =
                    "La persona a\u00fan usa una clave temporal: debe cambiarla antes de confirmar el v\u00ednculo." }),
                ResultadoConfirmacion.EsPropio => Results.Json(new { error = "Nadie confirma su propio v\u00ednculo." }, statusCode: StatusCodes.Status403Forbidden),
                _ => Results.StatusCode(StatusCodes.Status403Forbidden),
            };
        });

        g.MapPost("/revocar", async (string recurso, RevocarAcceso cuerpo, HttpContext http, IContextoInstitucion ctx,
            ICustodiaAccesos custodia, CancellationToken ct) =>
        {
            if (!RecursosReservados.Es(recurso)) return Results.NotFound();
            if (await CustodioApto(http, ctx, custodia, recurso, ct) is not { } c) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var motivo = (cuerpo.Motivo ?? "").Trim();
            if (motivo.Length == 0) return Results.BadRequest(new { error = "El motivo es obligatorio." });
            var accion = string.IsNullOrWhiteSpace(cuerpo.Accion) ? null : cuerpo.Accion.Trim();

            var n = await custodia.SuspenderAccesoAsync(c.Inst, cuerpo.UsuarioId, recurso, accion, motivo, ct);
            return n > 0 ? Results.NoContent() : Results.NotFound();
        });
    }

    private sealed record Custodio(Usuario Actor, long Inst);

    /// <summary>Actor custodia vigente y apta del recurso en la institucion de la sesion; null si no (o si es plataforma).</summary>
    private static async Task<Custodio?> CustodioApto(HttpContext http, IContextoInstitucion ctx, ICustodiaAccesos custodia,
        string recurso, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var inst = ctx.InstitucionId!.Value;
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { Activo: true } || actor.InstitucionId != inst) return null;
        if (!await custodia.EsCustodioAsync(inst, actor.Id, recurso, ct)) return null;
        if (await custodia.ValidarCandidatoAsync(inst, actor.Id, ct) is not null) return null;
        return new Custodio(actor, inst);
    }
}
