using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Incapacidades de la persona. RH registra y anula (incapacidades.registrar, acotado por poblacion); el funcionario
/// solo consulta las suyas (/me/incapacidades, sin escritura). Si el tipo no cuenta para antiguedad, el registro crea
/// en la misma transaccion un periodo no computable con las fechas de la boleta; anular lo retira.
/// </summary>
public static class IncapacidadesEndpoints
{
    public const string Recurso = "incapacidades";
    public const string Accion = "registrar";

    public sealed record IncapacidadAlta(long? TipoIncapacidadId, string? Boleta, DateOnly? FechaInicio, DateOnly? FechaFin,
        string? Diagnostico, long? IncapacidadOrigenId, string? Observacion);
    public sealed record AnulacionAlta(string? Motivo);
    public sealed record IncapacidadDto(long Id, long PersonaId, long TipoIncapacidadId, string Boleta, DateOnly FechaInicio,
        DateOnly FechaFin, int Dias, string? Diagnostico, long? IncapacidadOrigenId, string? Observacion, string Estado,
        long? CreadoPor, DateTimeOffset FechaCreacion, long? AnuladaPor, DateTimeOffset? FechaAnulacion, string? MotivoAnulacion,
        long? PeriodoNoComputableId, string TipoNombre, string Emisora);

    public static IncapacidadDto Dto(Incapacidad i, IReadOnlyDictionary<long, TipoIncapacidad> tipos) => new(i.Id, i.PersonaId, i.TipoIncapacidadId, i.Boleta, i.FechaInicio,
        i.FechaFin, i.Dias, i.Diagnostico, i.IncapacidadOrigenId, i.Observacion, i.Estado.ToString(), i.CreadoPor,
        i.FechaCreacion, i.AnuladaPor, i.FechaAnulacion, i.MotivoAnulacion, i.PeriodoNoComputableId,
        tipos.TryGetValue(i.TipoIncapacidadId, out var t) ? t.Nombre : "", tipos.TryGetValue(i.TipoIncapacidadId, out var t2) ? t2.Emisora.ToString() : "");

    /// <summary>Todos los tipos de la institucion (activos e inactivos): una incapacidad historica conserva el nombre de su tipo.</summary>
    private static async Task<IReadOnlyDictionary<long, TipoIncapacidad>> Tipos(ITipoIncapacidadRepositorio tipos, long inst, CancellationToken ct) =>
        (await tipos.ListarAsync(inst, false, ct)).ToDictionary(x => x.Id);

    public static void MapIncapacidades(this IEndpointRouteBuilder app)
    {
        // Tipos activos para el formulario de registro: el GET de configuracion exige configurar, esto solo registrar.
        app.MapGroup("/incapacidades/tipos").RequireAuthorization().RequierePermiso(Recurso, Accion).MapGet("", async (bool? soloActivos, ContextoInstitucionPeticion ctx, ITipoIncapacidadRepositorio tipos, CancellationToken ct) =>
            Results.Ok((await tipos.ListarAsync(ctx.InstitucionId!.Value, soloActivos ?? true, ct)).Select(IncapacidadesConfigEndpoints.Dto)));

        var g = app.MapGroup("/personas/{id:long}/incapacidades").RequireAuthorization().RequierePermiso(Recurso, Accion);

        g.MapGet("", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IIncapacidadRepositorio repo, ITipoIncapacidadRepositorio tiposRepo, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (!await Visible(http, personas, inst, id, ct)) return Results.NotFound();
            var mapa = await Tipos(tiposRepo, inst, ct);
            return Results.Ok((await repo.ListarDePersonaAsync(inst, id, ct)).Select(x => Dto(x, mapa)).ToList());
        });

        g.MapPost("", async (long id, IncapacidadAlta a, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            ITipoIncapacidadRepositorio tipos, IIncapacidadRepositorio repo, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (!await Visible(http, personas, inst, id, ct)) return Results.NotFound();
            if (a.TipoIncapacidadId is not { } tipoId) return Invalido("tipoIncapacidadId", "El tipo de incapacidad es obligatorio.");
            if (string.IsNullOrWhiteSpace(a.Boleta)) return Invalido("boleta", "La boleta es obligatoria.");
            if (a.Boleta.Trim().Length > 100) return Invalido("boleta", "La boleta no puede superar los 100 caracteres.");
            if (a.Diagnostico is { } diag && diag.Trim().Length > 500) return Invalido("diagnostico", "El diagn\u00f3stico no puede superar los 500 caracteres.");
            if (a.Observacion is { } obs && obs.Trim().Length > 1000) return Invalido("observacion", "La observaci\u00f3n no puede superar los 1000 caracteres.");
            if (a.FechaInicio is not { } ini) return Invalido("fechaInicio", "La fecha de inicio es obligatoria.");
            if (a.FechaFin is not { } fin) return Invalido("fechaFin", "La fecha de fin es obligatoria.");
            if (fin < ini) return Invalido("fechaFin", "La fecha de fin no puede ser anterior a la de inicio.");
            if (await tipos.ObtenerAsync(inst, tipoId, ct) is not { } tipo) return Invalido("tipoIncapacidadId", "El tipo de incapacidad no existe.");
            if (!tipo.Activo) return Results.Conflict(new { error = "El tipo de incapacidad est\u00e1 inactivo." });
            if (a.IncapacidadOrigenId is { } origenId
                && (await repo.ObtenerAsync(inst, origenId, ct) is not { } origen || origen.PersonaId != id))
                return Invalido("incapacidadOrigenId", "La incapacidad de origen no existe o pertenece a otra persona.");
            var ahora = DateTimeOffset.UtcNow;
            var inc = new Incapacidad
            {
                InstitucionId = inst, PersonaId = id, TipoIncapacidadId = tipoId, Boleta = a.Boleta.Trim(),
                FechaInicio = ini, FechaFin = fin, Dias = CalculoIncapacidad.DiasNaturales(ini, fin),
                Diagnostico = string.IsNullOrWhiteSpace(a.Diagnostico) ? null : a.Diagnostico.Trim(),
                IncapacidadOrigenId = a.IncapacidadOrigenId,
                Observacion = string.IsNullOrWhiteSpace(a.Observacion) ? null : a.Observacion.Trim(),
                CreadoPor = usuario.UsuarioId, FechaCreacion = ahora,
            };
            var periodo = tipo.CuentaAntiguedad ? null : new PeriodoNoComputable
            {
                InstitucionId = inst, PersonaId = id, Tipo = TipoPeriodoNoComputable.Incapacidad,
                Desde = ini, Hasta = fin, FechaCreacion = ahora,
            };
            return await repo.AgregarAsync(inc, periodo, usuario.UsuarioId ?? 0, ct) switch
            {
                ResultadoIncapacidad.Creado => Results.Created($"/personas/{id}/incapacidades/{inc.Id}", Dto(inc, await Tipos(tipos, inst, ct))),
                ResultadoIncapacidad.PersonaInexistente => Results.NotFound(),
                _ => Results.Conflict(new { error = "El tipo de incapacidad no es v\u00e1lido." }),
            };
        });

        g.MapPost("/{iid:long}/anular", async (long id, long iid, AnulacionAlta? a, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IIncapacidadRepositorio repo, ITipoIncapacidadRepositorio tiposRepo, IContextoUsuario usuario, CancellationToken ct) =>
        {
            var inst = ctx.InstitucionId!.Value;
            if (!await Visible(http, personas, inst, id, ct)) return Results.NotFound();
            if (await repo.ObtenerAsync(inst, iid, ct) is not { } inc || inc.PersonaId != id) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(a?.Motivo)) return Invalido("motivo", "El motivo de anulaci\u00f3n es obligatorio.");
            // El repositorio no protege contra una doble anulacion: se garantiza aqui.
            if (inc.Estado != EstadoIncapacidad.Registrada)
                return Results.Conflict(new { error = $"Solo se puede anular una incapacidad Registrada (estado actual: {inc.Estado})." });
            await repo.AnularAsync(inc, usuario.UsuarioId ?? 0, a.Motivo.Trim(), ct);
            return Results.Ok(Dto(inc, await Tipos(tiposRepo, inst, ct)));
        });

        app.MapGet("/me/incapacidades", async (HttpContext http, ContextoInstitucionPeticion ctx, IIncapacidadRepositorio repo, ITipoIncapacidadRepositorio tiposRepo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } personaId)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            var mapa = await Tipos(tiposRepo, inst, ct);
            return Results.Ok((await repo.ListarDePersonaAsync(inst, personaId, ct)).Select(x => Dto(x, mapa)).ToList());
        }).RequireAuthorization();
    }

    private static async Task<bool> Visible(HttpContext http, IPersonaRepositorio personas, long inst, long id, CancellationToken ct) =>
        await personas.ObtenerAsync(inst, id, ct) is { } persona && await AlcanceHelper.PersonaVisibleAsync(http, inst, persona, ct);

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
