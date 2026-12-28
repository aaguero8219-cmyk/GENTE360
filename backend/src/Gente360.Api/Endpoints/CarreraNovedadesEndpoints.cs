using System.Globalization;
using System.Text;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Novedades de carrera para planilla (Inc 27, HU-CAR-26). Requiere carrera.gestionar.
/// GET /carrera/novedades?periodo=yyyy-MM&amp;incluirEntregadas=false : lo mismo que saldria en el CSV, sin marcar nada.
/// GET /carrera/novedades/export?periodo=yyyy-MM&amp;incluirEntregadas=false : CSV (columnas en ExportadorNovedadesCarrera); marca las exportadas Entregada.
/// POST /carrera/novedades/conciliar : multipart (campo "archivo", CSV cedula,puntos_pagados) y lista las diferencias contra lo entregado.
/// </summary>
public static class CarreraNovedadesEndpoints
{
    private const long MaximoBytes = 5 * 1024 * 1024;

    public static void MapCarreraNovedades(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/carrera/novedades").RequireAuthorization().RequierePermiso(CarreraConfiguracionEndpoints.Recurso, "gestionar");

        g.MapGet("/", async (string? periodo, bool? incluirEntregadas, ContextoInstitucionPeticion ctx, ExportadorNovedadesCarrera exp, CancellationToken ct) =>
            Periodo(periodo, out var hasta) is { } error ? error : Results.Ok(await exp.ConsultarAsync(ctx.InstitucionId!.Value, hasta, incluirEntregadas ?? false, ct)));

        g.MapGet("/export", async (string? periodo, bool? incluirEntregadas, ContextoInstitucionPeticion ctx, IReloj reloj, ExportadorNovedadesCarrera exp, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (Periodo(periodo, out var hasta) is { } error) return error;
            var r = await exp.ExportarAsync(ctx.InstitucionId!.Value, hasta, incluirEntregadas ?? false, reloj.HoyCR(), ct);
            await bitacora.Registrar("carrera_novedades_exportadas", "novedad_carrera", null, $"periodo={periodo};filas={r.Filas};reexport={incluirEntregadas ?? false}", ct);
            return Results.File(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(r.Csv)).ToArray(), "text/csv; charset=utf-8",
                $"novedades-carrera-{periodo ?? "todas"}.csv");
        });

        g.MapPost("/conciliar", async (HttpContext http, ContextoInstitucionPeticion ctx, ExportadorNovedadesCarrera exp, CancellationToken ct) =>
        {
            if (!http.Request.HasFormContentType)
                return Results.UnprocessableEntity(new { error = "La solicitud debe ser multipart/form-data.", campo = "archivo" });
            IFormCollection form;
            try { form = await http.Request.ReadFormAsync(ct); }
            catch (InvalidDataException) { return TamanoExcedido(); }
            var archivo = form.Files.GetFile("archivo");
            if (archivo is null || archivo.Length == 0)
                return Results.UnprocessableEntity(new { error = "El archivo es obligatorio y no puede estar vac\u00edo.", campo = "archivo" });
            if (archivo.Length > MaximoBytes) return TamanoExcedido();
            using var lector = new StreamReader(archivo.OpenReadStream(), Encoding.UTF8, true);
            return Results.Ok(await exp.ConciliarAsync(ctx.InstitucionId!.Value, await lector.ReadToEndAsync(ct), ct));
        }).DisableAntiforgery();
    }

    /// <summary>Ultimo dia del periodo (null = sin limite) o la respuesta de error.</summary>
    private static IResult? Periodo(string? periodo, out DateOnly? hasta)
    {
        hasta = null;
        if (string.IsNullOrWhiteSpace(periodo)) return null;
        if (!DateOnly.TryParseExact(periodo + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ini))
            return Results.UnprocessableEntity(new { error = "El periodo debe tener formato yyyy-MM.", campo = "periodo" });
        hasta = ini.AddMonths(1).AddDays(-1);
        return null;
    }

    private static IResult TamanoExcedido() =>
        Results.Json(new { error = $"El archivo excede el tama\u00f1o m\u00e1ximo de {MaximoBytes / (1024 * 1024)} MB." }, statusCode: StatusCodes.Status413PayloadTooLarge);
}
