using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Equipo;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Vista de jefatura "Mi equipo" (solo lectura). Cada handler resuelve el alcance PROPIO del actor
/// (<see cref="IAlcancePoblacion"/>: su unidad + descendientes; admin / ver.todas = total) y lo aplica a toda consulta.
/// Sin poblacion (alcance vacio, no total) responde 403: no hay equipo que mostrar. Un filtro <c>unidadId</c> del cliente
/// solo puede acotar DENTRO del alcance, nunca ampliarlo.
/// </summary>
public static class EquipoEndpoints
{
    private const int TamanoMaximo = 100;
    private const int PaginaMaxima = 1_000_000;
    private const int MaxLongitudBusqueda = 100;
    private const int MaxPalabrasBusqueda = 5;
    private const int MaxDiasVencimientos = 365;

    /// <summary>Fila lean del equipo (sin direccion, telefono ni beneficiarios).</summary>
    public sealed record EquipoPersonaDto(
        long Id, string TipoIdentificacion, string NumeroIdentificacion, string Nombre, string PrimerApellido,
        string? SegundoApellido, string? Correo, long? UnidadId, string Estado, DateOnly FechaIngreso);

    public sealed record EquipoPaginaDto(IReadOnlyList<EquipoPersonaDto> Items, int Total, int Pagina, int Tamano);

    public static void MapEquipo(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/equipo").RequireAuthorization().RequierePermiso("personas", "ver");

        g.MapGet("/roster", async (HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio repo,
            IAlcancePoblacion alcancePob, string? texto, string? estado, long? unidadId, int? pagina, int? tamano, CancellationToken ct) =>
        {
            EstadoPersona? est = null;
            if (!string.IsNullOrWhiteSpace(estado))
            {
                if (!Enum.TryParse<EstadoPersona>(estado, true, out var e) || !Enum.IsDefined(e))
                    return Invalido("estado", "El estado no es v\u00e1lido (Preingreso, Activo, Pasivo).");
                est = e;
            }
            if (texto?.Length > MaxLongitudBusqueda)
                return Invalido("texto", "La b\u00fasqueda admite como m\u00e1ximo 100 caracteres.");
            if (texto is not null && texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > MaxPalabrasBusqueda)
                return Invalido("texto", "La b\u00fasqueda admite como m\u00e1ximo 5 palabras.");
            var pag = Math.Clamp(pagina ?? 1, 1, PaginaMaxima);
            var tam = Math.Clamp(tamano ?? 20, 1, TamanoMaximo);

            var (unidades, error) = await ResolverAsync(http, ctx, alcancePob, ct);
            if (error is not null) return error;
            // Una unidad fuera del alcance NO lo amplia: interseccion vacia = pagina vacia.
            if (unidadId is { } u && unidades is not null && !unidades.Contains(u))
                return Results.Ok(new EquipoPaginaDto([], 0, pag, tam));

            var r = await repo.BuscarAsync(ctx.InstitucionId!.Value,
                new FiltroPersonas(texto, est, unidadId, pag, tam, unidades), ct);
            return Results.Ok(new EquipoPaginaDto(r.Items.Select(Dto).ToList(), r.Total, r.Pagina, r.Tamano));
        });

        // Resumen = dotacion + vacaciones. Pendientes y vencimientos van en endpoints aparte (los consume el front por separado).
        g.MapGet("/resumen", async (HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcancePob,
            IEquipoConsulta consulta, IReloj reloj, CancellationToken ct) =>
        {
            var (unidades, error) = await ResolverAsync(http, ctx, alcancePob, ct);
            if (error is not null) return error;
            var inst = ctx.InstitucionId!.Value;
            var corte = reloj.HoyCR();
            var dotacion = await consulta.DotacionAsync(inst, unidades, corte, ct);
            var vacaciones = await consulta.VacacionesAsync(inst, unidades, corte, ct);
            return Results.Ok(new EquipoResumen(dotacion, vacaciones));
        });

        // Proximos vencimientos del equipo: nombramientos a plazo fijo e incapacidades por terminar en los proximos `dias` (1..365).
        g.MapGet("/vencimientos", async (HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcancePob,
            IEquipoConsulta consulta, IReloj reloj, int? dias, CancellationToken ct) =>
        {
            var d = dias ?? 30;
            if (d < 1 || d > MaxDiasVencimientos)
                return Invalido("dias", "Los d\u00edas deben estar entre 1 y 365.");
            var (unidades, error) = await ResolverAsync(http, ctx, alcancePob, ct);
            if (error is not null) return error;
            return Results.Ok(await consulta.VencimientosAsync(ctx.InstitucionId!.Value, unidades, reloj.HoyCR(), d, ct));
        });
    }

    /// <summary>Alcance propio del actor: (null, null) = total; (conjunto, null) = su poblacion; (_, 403) = sin equipo.</summary>
    private static async Task<(IReadOnlySet<long>? Unidades, IResult? Error)> ResolverAsync(
        HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcancePob, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null }) return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        var alcance = await alcancePob.ResolverAsync(actor, ctx.InstitucionId.Value, ct);
        if (!alcance.EsTotal && alcance.UnidadIds!.Count == 0) return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        return (alcance.EsTotal ? null : alcance.UnidadIds, null);
    }

    private static EquipoPersonaDto Dto(Persona p) => new(
        p.Id, p.TipoIdentificacion.ToString(), p.NumeroIdentificacion, p.Nombre, p.PrimerApellido, p.SegundoApellido,
        p.Correo, p.UnidadId, p.Estado.ToString(), p.FechaIngreso);

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
