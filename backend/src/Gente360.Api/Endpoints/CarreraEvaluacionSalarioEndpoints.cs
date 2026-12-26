using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Carga por CSV (multipart, campo "archivo") de insumos de Carrera Profesional (Inc 27): evaluacion anual (HU-CAR-08) y salario de referencia.
/// POST /carrera/evaluaciones/cargar y POST /carrera/salario-referencia/cargar. Requieren carrera.gestionar. Columnas en ImportadorEvaluacionSalario.
/// </summary>
public static class CarreraEvaluacionSalarioEndpoints
{
    public static void MapCarreraEvaluacionSalario(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/carrera").RequireAuthorization().RequierePermiso(CarreraConfiguracionEndpoints.Recurso, "gestionar");

        g.MapPost("/evaluaciones/cargar", async (HttpContext http, ContextoInstitucionPeticion ctx, ImportadorEvaluacionSalario imp, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var (texto, error) = await CarreraMigracionEndpoints.LeerAsync(http, ct);
            if (error is not null) return error;
            var r = await imp.CargarEvaluacionesAsync(ctx.InstitucionId!.Value, texto!, ct);
            await bitacora.Registrar("carrera_evaluaciones_cargadas", "evaluacion_anual", null, $"creados={r.Creados};existentes={r.Existentes};errores={r.Errores.Count}", ct);
            return Results.Ok(r);
        }).DisableAntiforgery();

        g.MapPost("/salario-referencia/cargar", async (HttpContext http, ContextoInstitucionPeticion ctx, IReloj reloj, ImportadorEvaluacionSalario imp, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var (texto, error) = await CarreraMigracionEndpoints.LeerAsync(http, ct);
            if (error is not null) return error;
            var r = await imp.CargarSalariosAsync(ctx.InstitucionId!.Value, texto!, reloj.HoyCR(), ct);
            await bitacora.Registrar("carrera_salario_referencia_cargado", "salario_referencia", null, $"creados={r.Creados};errores={r.Errores.Count}", ct);
            return Results.Ok(r);
        }).DisableAntiforgery();
    }
}
