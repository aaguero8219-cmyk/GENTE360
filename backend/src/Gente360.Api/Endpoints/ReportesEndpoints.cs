using System.Globalization;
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

        // ---- Exportacion CSV (mismo grupo: heredan el gate reportes.ver) ----
        g.MapGet("/dotacion.csv", async (HttpContext http, ContextoInstitucionPeticion ctx, IReportesConsulta consulta, IReloj reloj, CancellationToken ct) =>
        {
            var corte = reloj.HoyCR();
            var filas = await consulta.DotacionDetalleAsync(ctx.InstitucionId!.Value, corte, ct);
            return Csv(http, $"reportes-dotacion-{corte:yyyy-MM-dd}.csv",
                ["Identificacion", "Nombre", "Unidad", "Estado", "Condicion", "Fecha ingreso", "Antiguedad (anios)", "Antiguedad (meses)"],
                filas.Select(f => (IReadOnlyList<string>)[f.Identificacion, f.Nombre, f.Unidad, f.Estado, f.Condicion,
                    Fecha(f.FechaIngreso), Num(f.AntiguedadAnios), Num(f.AntiguedadMeses)]));
        });

        g.MapGet("/vacaciones.csv", async (HttpContext http, ContextoInstitucionPeticion ctx, IReportesConsulta consulta, IReloj reloj, CancellationToken ct) =>
        {
            var corte = reloj.HoyCR();
            var filas = await consulta.VacacionesDetalleAsync(ctx.InstitucionId!.Value, corte, ct);
            return Csv(http, $"reportes-vacaciones-{corte:yyyy-MM-dd}.csv",
                ["Identificacion", "Nombre", "Unidad", "Programa", "Devengado", "Reservado", "Disponible", "Consumido"],
                filas.Select(f => (IReadOnlyList<string>)[f.Identificacion, f.Nombre, f.Unidad, f.Programa,
                    Num(f.Devengado), Num(f.Reservado), Num(f.Disponible), Num(f.Consumido)]));
        });

        g.MapGet("/permisos.csv", async (int? anio, HttpContext http, ContextoInstitucionPeticion ctx, IReportesConsulta consulta, IReloj reloj, CancellationToken ct) =>
        {
            var a = anio ?? reloj.HoyCR().Year;
            var filas = await consulta.PermisosDetalleAsync(ctx.InstitucionId!.Value, a, ct);
            return Csv(http, $"reportes-permisos-{a}.csv",
                ["Identificacion", "Nombre", "Tipo", "Periodo", "Cantidad", "Unidad de medida", "Estado"],
                filas.Select(f => (IReadOnlyList<string>)[f.Identificacion, f.Nombre, f.Tipo, f.Periodo, Num(f.Cantidad), f.UnidadMedida, f.Estado]));
        });

        g.MapGet("/incapacidades.csv", async (int? anio, HttpContext http, ContextoInstitucionPeticion ctx, IReportesConsulta consulta, IReloj reloj, CancellationToken ct) =>
        {
            var a = anio ?? reloj.HoyCR().Year;
            var filas = await consulta.IncapacidadesDetalleAsync(ctx.InstitucionId!.Value, a, ct);
            return Csv(http, $"reportes-incapacidades-{a}.csv",
                ["Identificacion", "Nombre", "Tipo", "Emisora", "Fecha inicio", "Fecha fin", "Dias", "Boleta", "Estado"],
                filas.Select(f => (IReadOnlyList<string>)[f.Identificacion, f.Nombre, f.Tipo, f.Emisora,
                    Fecha(f.FechaInicio), Fecha(f.FechaFin), Num(f.Dias), f.Boleta, f.Estado]));
        });

        g.MapGet("/atestados.csv", async (HttpContext http, ContextoInstitucionPeticion ctx, IReportesConsulta consulta, IReloj reloj, CancellationToken ct) =>
        {
            var filas = await consulta.AtestadosDetalleAsync(ctx.InstitucionId!.Value, ct);
            return Csv(http, $"reportes-atestados-{reloj.HoyCR():yyyy-MM-dd}.csv",
                ["Identificacion", "Nombre", "Tipo", "Estado"],
                filas.Select(f => (IReadOnlyList<string>)[f.Identificacion, f.Nombre, f.Tipo, f.Estado]));
        });
    }

    private static string Fecha(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Num(decimal n) => n.ToString(CultureInfo.InvariantCulture);
    private static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static IResult Csv(HttpContext http, string archivo, string[] encabezados, IEnumerable<IReadOnlyList<string>> filas)
    {
        http.Response.Headers.Append("Content-Disposition", $"attachment; filename=\"{archivo}\"");
        return Results.Text(CsvEscribir.Generar(encabezados, filas), "text/csv; charset=utf-8");
    }
}
