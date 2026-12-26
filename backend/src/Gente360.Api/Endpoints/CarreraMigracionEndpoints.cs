using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Migracion de puntos de Carrera Profesional (Inc 27, HU-CAR-29). Requiere carrera.gestionar (lectura y escritura).
/// POST /carrera/migracion/sembrar (desde campos existentes), /validar (CSV, dry-run: no guarda), /aplicar (CSV) y /conciliar (CSV de planilla).
/// Los CSV van como multipart (campo "archivo"); columnas en ImportadorPuntosCarrera.
/// </summary>
public static class CarreraMigracionEndpoints
{
    private const long MaximoBytes = 5 * 1024 * 1024;

    public static void MapCarreraMigracion(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/carrera/migracion").RequireAuthorization().RequierePermiso(CarreraConfiguracionEndpoints.Recurso, "gestionar");

        g.MapPost("/sembrar", async (ContextoInstitucionPeticion ctx, IReloj reloj, SembradorReconocimientosExistentes sembrador, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            var r = await sembrador.SembrarAsync(ctx.InstitucionId!.Value, reloj.HoyCR(), ct);
            await bitacora.Registrar("carrera_migracion_sembrada", "reconocimiento_carrera", null, $"creados={r.Creados};porValidar={r.PorValidar}", ct);
            return Results.Ok(r);
        });

        g.MapPost("/validar", (HttpContext http, ContextoInstitucionPeticion ctx, IReloj reloj, ImportadorPuntosCarrera imp, IBitacoraServicio bitacora, CancellationToken ct) =>
            Importar(http, ctx, reloj, imp, bitacora, aplicar: false, ct)).DisableAntiforgery();
        g.MapPost("/aplicar", (HttpContext http, ContextoInstitucionPeticion ctx, IReloj reloj, ImportadorPuntosCarrera imp, IBitacoraServicio bitacora, CancellationToken ct) =>
            Importar(http, ctx, reloj, imp, bitacora, aplicar: true, ct)).DisableAntiforgery();

        g.MapPost("/conciliar", async (HttpContext http, ContextoInstitucionPeticion ctx, ImportadorPuntosCarrera imp, CancellationToken ct) =>
        {
            var (texto, error) = await LeerAsync(http, ct);
            if (error is not null) return error;
            return Results.Ok(await imp.ConciliarAsync(ctx.InstitucionId!.Value, texto!, ct));
        }).DisableAntiforgery();
    }

    private static async Task<IResult> Importar(HttpContext http, ContextoInstitucionPeticion ctx, IReloj reloj, ImportadorPuntosCarrera imp,
        IBitacoraServicio bitacora, bool aplicar, CancellationToken ct)
    {
        var (texto, error) = await LeerAsync(http, ct);
        if (error is not null) return error;
        var r = await imp.ProcesarAsync(ctx.InstitucionId!.Value, texto!, reloj.HoyCR(), aplicar, ct);
        if (aplicar)
            await bitacora.Registrar("carrera_migracion_aplicada", "reconocimiento_carrera", null,
                $"creados={r.Creados};porValidar={r.PorValidar};historicos={r.Historicos};errores={r.Errores.Count}", ct);
        return Results.Ok(r);
    }

    internal static async Task<(string? Texto, IResult? Error)> LeerAsync(HttpContext http, CancellationToken ct)
    {
        if (!http.Request.HasFormContentType)
            return (null, Results.UnprocessableEntity(new { error = "La solicitud debe ser multipart/form-data.", campo = "archivo" }));
        if (http.Request.ContentLength > MaximoBytes + 1024 * 1024) return (null, TamanoExcedido());
        var limite = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limite is { IsReadOnly: false }) limite.MaxRequestBodySize = MaximoBytes + 1024 * 1024;
        IFormCollection form;
        try { form = await http.Request.ReadFormAsync(ct); }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { return (null, TamanoExcedido()); }
        catch (InvalidDataException) { return (null, TamanoExcedido()); }
        var archivo = form.Files.GetFile("archivo");
        if (archivo is null || archivo.Length == 0)
            return (null, Results.UnprocessableEntity(new { error = "El archivo es obligatorio y no puede estar vac\u00edo.", campo = "archivo" }));
        if (archivo.Length > MaximoBytes) return (null, TamanoExcedido());
        using var lector = new StreamReader(archivo.OpenReadStream(), System.Text.Encoding.UTF8, true);
        return (await lector.ReadToEndAsync(ct), null);
    }

    private static IResult TamanoExcedido() =>
        Results.Json(new { error = $"El archivo excede el tama\u00f1o m\u00e1ximo de {MaximoBytes / (1024 * 1024)} MB." }, statusCode: StatusCodes.Status413PayloadTooLarge);
}
