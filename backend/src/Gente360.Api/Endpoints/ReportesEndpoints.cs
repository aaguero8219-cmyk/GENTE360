using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Reportes;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Reportes de RH en JSON (resumen para el tablero). Todo el grupo exige reportes.ver; la institucion sale del contexto
/// de la peticion (nunca de un parametro) y el anio/corte por defecto del reloj de Costa Rica.
/// </summary>
public static class ReportesEndpoints
{
    public const string Recurso = "reportes";
    public const string Accion = "ver";

    public static void MapReportes(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/reportes").RequireAuthorization().RequierePermiso(Recurso, Accion);

        g.MapGet("/dotacion", async (ContextoInstitucionPeticion ctx, IReportesConsulta consulta, IReloj reloj, CancellationToken ct) =>
            Results.Ok(await consulta.DotacionAsync(ctx.InstitucionId!.Value, reloj.HoyCR(), ct)));

        g.MapGet("/vacaciones", async (ContextoInstitucionPeticion ctx, IReportesConsulta consulta, IReloj reloj, CancellationToken ct) =>
            Results.Ok(await consulta.VacacionesAsync(ctx.InstitucionId!.Value, reloj.HoyCR(), ct)));

        g.MapGet("/permisos", async (int? anio, ContextoInstitucionPeticion ctx, IReportesConsulta consulta, IReloj reloj, CancellationToken ct) =>
            Results.Ok(await consulta.PermisosAsync(ctx.InstitucionId!.Value, anio ?? reloj.HoyCR().Year, ct)));

        g.MapGet("/incapacidades", async (int? anio, ContextoInstitucionPeticion ctx, IReportesConsulta consulta, IReloj reloj, CancellationToken ct) =>
            Results.Ok(await consulta.IncapacidadesAsync(ctx.InstitucionId!.Value, anio ?? reloj.HoyCR().Year, ct)));

        g.MapGet("/atestados", async (ContextoInstitucionPeticion ctx, IReportesConsulta consulta, CancellationToken ct) =>
            Results.Ok(await consulta.AtestadosAsync(ctx.InstitucionId!.Value, ct)));
    }
}
