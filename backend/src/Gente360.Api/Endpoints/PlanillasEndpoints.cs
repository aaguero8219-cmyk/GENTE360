using Gente360.Api.Seguridad;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Grupo /planillas. Orden de la compuerta: autenticacion -> modulo activo -> permiso reservado planilla.* (Puede exige el
/// permiso explicito y la confirmacion de custodia; no hay bypass de administracion ni de plataforma). Nunca usar aqui
/// RequiereAdminInstitucion, RequierePermisoEscritura ni EsAdminInstitucion.
/// </summary>
public static class PlanillasEndpoints
{
    /// <summary>Estado del modulo para quien consulta: sin datos salariales, solo que acciones de planilla puede ejercer.</summary>
    public sealed record EstadoPlanillas(bool ModuloActivo, bool Ver, bool Calcular, bool Configurar, bool Revisar);

    public static void MapPlanillas(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/planillas")
            .RequireAuthorization()
            .RequiereModulo(ModulosInstitucion.Planillas)
            .RequierePermiso(RecursosReservados.Planilla, "ver");

        g.MapGet("/estado", async (HttpContext http, IAutorizacion autorizacion, CancellationToken ct) =>
        {
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            bool Puede(string accion) => autorizacion.Puede(actor, RecursosReservados.Planilla, accion);
            return Results.Ok(new EstadoPlanillas(true, Puede("ver"), Puede("calcular"), Puede("configurar"), Puede("revisar")));
        });

        // Configuracion institucional y excepciones: mismos filtros (y en el mismo orden) que el resto del grupo.
        g.MapPlanillasConfiguracion();

        // Conceptos versionados: proponer con planilla.configurar; aprobar o rechazar con planilla.revisar.
        g.MapPlanillasConceptos();

        // Inc 32: escalas salariales; armar y enviar con planilla.configurar, aprobar o rechazar con planilla.revisar + step-up.
        g.MapPlanillasEscalas();

        // Pluses salariales (RQ 08-17): catalogo de mantenimiento; alta y edicion con planilla.configurar.
        g.MapPlanillasPluses();

        // Inc 33: calendario, personas de planilla (esquema salarial) y revision de insumos.
        g.MapPlanillasPeriodos();
        g.MapPlanillasPersonas();

        // Inc 33.2: pluses reconocidos a la persona (aprobar y rechazar van por la misma bandeja de revision).
        g.MapPlanillasComponentes();

        // Inc 33.2: novedades de Gente 360 (nombramientos, ceses, carrera) y novedades manuales con doble aprobacion.
        g.MapPlanillasNovedades();

        // Inc 33.2: reporte de datos faltantes antes del calculo (solo informa; el Inc 35 lo reutiliza).
        g.MapPlanillasDatosFaltantes();

        // Inc 35: rebajas de la persona (a mano y por archivo) con doble control.
        g.MapPlanillasRebajos();

        // Inc 35: corridas de precalculo (lanzar y anular con planilla.calcular; resultados y detalle con planilla.ver).
        g.MapPlanillasCorridas();

        // Inc 34: valores de los pluses asignados a un puesto (captura y cierre con planilla.configurar).
        g.MapPlanillasValoresPuesto();
    }
}
