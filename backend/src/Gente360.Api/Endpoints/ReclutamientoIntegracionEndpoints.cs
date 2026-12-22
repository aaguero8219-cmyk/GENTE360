using Gente360.Api.Seguridad;
using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Persistencia;
using Microsoft.Extensions.Options;

namespace Gente360.Api.Endpoints;

/// <summary>Administracion de la integracion con Reclutamiento y Seleccion: estado y sincronizacion de catalogos.</summary>
public static class ReclutamientoIntegracionEndpoints
{
    public const string Recurso = "reclutamiento";

    public static void MapReclutamientoIntegracion(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/integracion/reclutamiento").RequireAuthorization().RequiereAdminInstitucion();
        var gestion = app.MapGroup("/integracion/reclutamiento").RequireAuthorization().RequierePermiso(Recurso, "gestionar");

        admin.MapPost("/sincronizar", async (IOptions<ReclutamientoOpciones> opc, ContextoInstitucionPeticion ctx,
            ISincronizadorReclutamiento sync, CancellationToken ct) =>
        {
            if (!opc.Value.Habilitado)
                return Results.Json(new { habilitado = false, error = "La integraci\u00f3n con Reclutamiento no est\u00e1 habilitada." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            if (!EsInstitucionConfigurada(opc.Value, ctx)) return NoConfigurada();
            var r = await sync.SincronizarTodoAsync(ct);
            return Results.Ok(r);
        });

        gestion.MapGet("/estado", async (IOptions<ReclutamientoOpciones> opc, ContextoInstitucionPeticion ctx, IServiceProvider sp,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            if (!opc.Value.Habilitado) return Results.Ok(new { habilitado = false });
            if (!EsInstitucionConfigurada(opc.Value, ctx)) return NoConfigurada();
            var cliente = sp.GetService<IClienteReclutamiento>();
            if (cliente is null) return Results.Ok(new { habilitado = false });
            try
            {
                var e = await cliente.EstadoAsync(ct);
                return Results.Ok(new { habilitado = true, e.Ok, e.Api, e.Version, e.Ambiente, e.Hora });
            }
            catch (ErrorReclutamientoException ex)
            {
                logs.CreateLogger("Reclutamiento").LogWarning(ex, "Fallo al consultar el estado de Reclutamiento.");
                return Results.Json(new { habilitado = true, ok = false, error = "Reclutamiento rechaz\u00f3 la solicitud.", estadoRs = ex.Estado },
                    statusCode: StatusCodes.Status502BadGateway);
            }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException
                || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                logs.CreateLogger("Reclutamiento").LogWarning(ex, "Fallo al consultar el estado de Reclutamiento.");
                return Results.Json(new { habilitado = true, ok = false, error = "No se pudo contactar a Reclutamiento. Intente de nuevo." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }

    /// <summary>La integracion esta ligada a UNA institucion (config); solo esa puede sincronizar o consultar el estado.</summary>
    private static bool EsInstitucionConfigurada(ReclutamientoOpciones opc, ContextoInstitucionPeticion ctx) =>
        opc.InstitucionId > 0 && ctx.InstitucionId == opc.InstitucionId;

    private static IResult NoConfigurada() =>
        Results.Json(new { error = "La integraci\u00f3n de Reclutamiento no est\u00e1 configurada para esta instituci\u00f3n." },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
