using Gente360.Api.Seguridad;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>Configuracion de la reautenticacion (step-up) exigida en las aprobaciones. GET: lectura autenticada; PUT: solo admin de instituci\u00f3n.</summary>
public static class AprobacionesConfigEndpoints
{
    public sealed record StepUpDto(string? Modo);

    public static void MapAprobacionesConfig(this IEndpointRouteBuilder app)
    {
        var lectura = app.MapGroup("/aprobaciones/config").RequireAuthorization();
        var escritura = app.MapGroup("/aprobaciones/config").RequireAuthorization().RequiereAdminInstitucion();

        lectura.MapGet("/step-up", async (ContextoInstitucionPeticion ctx, IParametrosStepUpRepositorio repo, CancellationToken ct) =>
            Results.Ok(new StepUpDto((await repo.ObtenerOEfimeroAsync(ctx.InstitucionId!.Value, ct)).Modo.ToString())));

        escritura.MapPut("/step-up", async (StepUpDto a, ContextoInstitucionPeticion ctx, IParametrosStepUpRepositorio repo,
            IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (!Enum.TryParse<ModoStepUp>(a.Modo, ignoreCase: false, out var modo) || !Enum.IsDefined(modo))
                return Results.BadRequest(new { error = "El modo de step-up no es v\u00e1lido (Clave o ClaveOTotp)." });
            await repo.GuardarAsync(inst, new ParametrosStepUp { InstitucionId = inst, Modo = modo }, usuario.UsuarioId ?? 0, ct);
            return Results.Ok(new StepUpDto((await repo.ObtenerOEfimeroAsync(inst, ct)).Modo.ToString()));
        });
    }
}
