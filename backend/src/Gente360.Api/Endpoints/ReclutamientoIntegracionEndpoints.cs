using Gente360.Api.Seguridad;
using Gente360.Dominio.Reclutamiento;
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

        admin.MapPost("/sincronizar", async (IOptions<ReclutamientoOpciones> opc, ISincronizadorReclutamiento sync, CancellationToken ct) =>
        {
            if (!opc.Value.Habilitado)
                return Results.Json(new { habilitado = false, error = "La integraci\u00f3n con Reclutamiento no est\u00e1 habilitada." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            var r = await sync.SincronizarTodoAsync(ct);
            return Results.Ok(r);
        });

        gestion.MapGet("/estado", async (IOptions<ReclutamientoOpciones> opc, IServiceProvider sp, CancellationToken ct) =>
        {
            if (!opc.Value.Habilitado) return Results.Ok(new { habilitado = false });
            var cliente = sp.GetService<IClienteReclutamiento>();
            if (cliente is null) return Results.Ok(new { habilitado = false });
            try
            {
                var e = await cliente.EstadoAsync(ct);
                return Results.Ok(new { habilitado = true, e.Ok, e.Api, e.Version, e.Ambiente, e.Hora });
            }
            catch (ErrorReclutamientoException ex)
            {
                return Results.Json(new { habilitado = true, ok = false, error = ex.Mensaje, estadoRs = ex.Estado },
                    statusCode: StatusCodes.Status502BadGateway);
            }
            catch (HttpRequestException ex)
            {
                return Results.Json(new { habilitado = true, ok = false, error = ex.Message },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }
}
