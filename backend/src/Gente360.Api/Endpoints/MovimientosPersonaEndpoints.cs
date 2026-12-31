using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Reportes;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Historial de movimientos de una persona (JSON, XLSX, PDF), completo o por tipo y rango de fechas. Terceros: expediente.ver +
/// alcance de poblacion (fuera de alcance = 404); incapacidades solo con incapacidades.registrar y carrera solo con carrera.ver.
/// La persona consulta el suyo completo en /me/movimientos.
/// </summary>
public static class MovimientosPersonaEndpoints
{
    public sealed record ConteoDto(string Tipo, string Texto, int Cantidad);
    public sealed record MovimientoDto(string Tipo, string TipoTexto, DateOnly Fecha, string Descripcion, string? Detalle, DateOnly? Desde,
        DateOnly? Hasta, decimal? Cantidad, string? Unidad, string Estado, string? Referencia);
    public sealed record HistorialDto(IReadOnlyList<ConteoDto> Conteos, IReadOnlyList<MovimientoDto> Movimientos);

    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static void MapMovimientosPersona(this IEndpointRouteBuilder app)
    {
        foreach (var formato in new[] { "", ".xlsx", ".pdf" })
        {
            app.MapGet("/personas/{id:long}/movimientos" + formato, async (long id, string? tipo, DateOnly? desde, DateOnly? hasta, HttpContext http,
                ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, IAlcancePoblacion alcance, IAutorizacion autorizacion,
                IHistorialMovimientosConsulta consulta, IGeneradorHistorialMovimientos generador, IReloj reloj, CancellationToken ct) =>
            {
                if (await VacacionesEndpoints.ActorConPermiso(http, ctx, "expediente", "ver", ct) is not { } actor)
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                var inst = ctx.InstitucionId!.Value;
                if (await personas.ObtenerAsync(inst, id, ct) is null
                    || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
                var visibles = Enum.GetValues<TipoMovimientoPersona>().ToHashSet();
                if (!autorizacion.Puede(actor, "incapacidades", "registrar")) visibles.Remove(TipoMovimientoPersona.Incapacidad);
                if (!autorizacion.Puede(actor, "carrera", "ver")) visibles.Remove(TipoMovimientoPersona.Carrera);
                return await ResponderAsync(inst, id, visibles, tipo, desde, hasta, formato, consulta, generador, reloj, ct);
            }).RequireAuthorization();

            app.MapGet("/me/movimientos" + formato, async (string? tipo, DateOnly? desde, DateOnly? hasta, HttpContext http,
                ContextoInstitucionPeticion ctx, IHistorialMovimientosConsulta consulta, IGeneradorHistorialMovimientos generador,
                IReloj reloj, CancellationToken ct) =>
            {
                var actor = await ActorHelper.CargarAsync(http, ct);
                if (ctx.InstitucionId is not { } inst || actor is null || actor.InstitucionId != inst)
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                if (actor.PersonaId is not { } personaId)
                    return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
                return await ResponderAsync(inst, personaId, Enum.GetValues<TipoMovimientoPersona>().ToHashSet(), tipo, desde, hasta, formato,
                    consulta, generador, reloj, ct);
            }).RequireAuthorization();
        }
    }

    private static async Task<IResult> ResponderAsync(long inst, long personaId, HashSet<TipoMovimientoPersona> visibles, string? tipo,
        DateOnly? desde, DateOnly? hasta, string formato, IHistorialMovimientosConsulta consulta, IGeneradorHistorialMovimientos generador,
        IReloj reloj, CancellationToken ct)
    {
        var tipos = new HashSet<TipoMovimientoPersona>();
        foreach (var t in (tipo ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Enum.TryParse<TipoMovimientoPersona>(t, true, out var v) || !Enum.IsDefined(v))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["tipo"] = ["El tipo de movimiento no existe."] });
            if (!visibles.Contains(v)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            tipos.Add(v);
        }
        if (desde > hasta)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["hasta"] = ["La fecha final no puede ser anterior a la inicial."] });

        if (await consulta.ObtenerAsync(inst, personaId, visibles, tipos, desde, hasta, reloj.HoyCR(), ct) is not { } h) return Results.NotFound();
        var archivo = $"movimientos-{personaId}{(tipos.Count == 1 ? "-" + tipos.First().ToString().ToLowerInvariant() : "")}{formato}";
        return formato switch
        {
            ".xlsx" => Results.File(generador.Xls(h), Xlsx, archivo),
            ".pdf" => Results.File(generador.Pdf(h), "application/pdf", archivo),
            _ => Results.Ok(new HistorialDto(h.Conteos.Select(c => new ConteoDto(c.Tipo.ToString(), c.Texto, c.Cantidad)).ToList(),
                h.Movimientos.Select(m => new MovimientoDto(m.Tipo.ToString(), TextoMovimiento.De(m.Tipo), m.Fecha, m.Descripcion, m.Detalle,
                    m.Desde, m.Hasta, m.Cantidad, m.Unidad, m.Estado, m.Referencia)).ToList())),
        };
    }
}
