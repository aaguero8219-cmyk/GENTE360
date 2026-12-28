using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>Nombramientos con vigencia y cese. Lectura = personas.ver; crear nombramiento/cese = personas.editar.</summary>
public static class NombramientosEndpoints
{
    public const string Recurso = "personas";

    public sealed record NombramientoAlta(
        string? Puesto, string? Clase, string? Especialidad, long? UnidadId, string? Jornada, string? Condicion,
        string? NumeroAccionPersonal, DateOnly? VigenciaDesde, DateOnly? VigenciaHasta, long? PlazaId, long? JornadaId = null);

    public sealed record NombramientoDto(
        long Id, long PersonaId, string Puesto, string Clase, string? Especialidad, long? UnidadId, string Jornada,
        string Condicion, string? NumeroAccionPersonal, DateOnly VigenciaDesde, DateOnly? VigenciaHasta, long? JornadaId = null);

    public sealed record CeseSolicitud(string? Motivo, DateOnly? Fecha, string? NumeroAccionPersonal);

    public sealed record CeseDto(long Id, long PersonaId, long? NombramientoId, string Motivo, DateOnly Fecha, string? NumeroAccionPersonal);

    public static void MapNombramientos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/personas/{id:long}").RequireAuthorization();

        g.MapGet("/nombramientos", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, INombramientoRepositorio repo, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "ver", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await personas.ObtenerAsync(ctx.InstitucionId!.Value, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, ctx.InstitucionId!.Value, persona, ct)) return Results.NotFound();
            return Results.Ok((await repo.ListarAsync(ctx.InstitucionId!.Value, id, ct)).Select(Dto).ToList());
        });

        g.MapGet("/nombramientos/vigente", async (long id, DateOnly? fecha, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, INombramientoRepositorio repo, IReloj reloj, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "ver", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await personas.ObtenerAsync(ctx.InstitucionId!.Value, id, ct) is not { } persona || !await AlcanceHelper.PersonaVisibleAsync(http, ctx.InstitucionId!.Value, persona, ct)) return Results.NotFound();
            return await repo.VigenteEnAsync(ctx.InstitucionId!.Value, id, fecha ?? reloj.HoyCR(), ct) is { } n
                ? Results.Ok(Dto(n)) : Results.NotFound();
        });

        g.MapPost("/nombramientos", async (long id, NombramientoAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            INombramientoRepositorio repo, IReloj reloj, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "editar", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var (datos, error) = Validar(id, a, reloj);
            if (error is not null) return error;
            var (resultado, creado) = await repo.CrearAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, datos!, ct);
            return resultado switch
            {
                ResultadoNombramiento.Creado => Results.Created($"/personas/{id}/nombramientos/{creado!.Id}", Dto(creado)),
                ResultadoNombramiento.PersonaInexistente => Results.NotFound(),
                ResultadoNombramiento.UnidadInvalida => Invalido("unidadId", "La unidad no existe en esta instituci\u00f3n."),
                ResultadoNombramiento.JornadaInvalida => Invalido("jornadaId", "La jornada no existe en el cat\u00e1logo de esta instituci\u00f3n o est\u00e1 inactiva."),
                ResultadoNombramiento.PlazaInvalida => Invalido("plazaId", "La plaza no existe, no est\u00e1 activa o no corresponde (unidad, clase o jornada)."),
                ResultadoNombramiento.PlazaOcupada => Results.Conflict(new { error = "La plaza ya est\u00e1 ocupada por otro nombramiento vigente." }),
                ResultadoNombramiento.SustitutoNoInterino => Results.Conflict(new { error = "La plaza tiene al titular ausente: solo admite un nombramiento Interino como sustituci\u00f3n." }),
                ResultadoNombramiento.PlazaConSustituto => Results.Conflict(new { error = "La plaza tiene un sustituto vigente sin ausencia que lo respalde: primero se cierra al interino." }),
                ResultadoNombramiento.SustitutoTraslapado => Results.Conflict(new { error = "La plaza ya tiene un sustituto vigente en esas fechas." }),
                ResultadoNombramiento.SustitutoExcedeAusencia => Results.Conflict(new { error = "La ausencia del titular ya tiene fecha de reintegro: el sustituto debe terminar a m\u00e1s tardar ese d\u00eda." }),
                _ => Results.Conflict(new { error = "El nombramiento se traslapa con otro nombramiento de la persona." }),
            };
        });

        g.MapPost("/cese", async (long id, CeseSolicitud s, HttpContext http, ContextoInstitucionPeticion ctx,
            INombramientoRepositorio repo, IReloj reloj, IContextoUsuario usuario, CancellationToken ct) =>
        {
            if (!await Puede(http, ctx, "editar", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (string.IsNullOrWhiteSpace(s.Motivo) || s.Motivo.Trim().Length > 500)
                return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 500 caracteres).");
            if (s.NumeroAccionPersonal?.Length > 100)
                return Invalido("numeroAccionPersonal", "M\u00e1ximo 100 caracteres.");
            var fecha = s.Fecha ?? reloj.HoyCR();
            var accion = string.IsNullOrWhiteSpace(s.NumeroAccionPersonal) ? null : s.NumeroAccionPersonal.Trim();
            var (resultado, cese) = await repo.CesarAsync(ctx.InstitucionId!.Value, usuario.UsuarioId, id, s.Motivo.Trim(), fecha, accion, ct);
            return resultado switch
            {
                ResultadoCese.Cesada => Results.Created($"/personas/{id}",
                    new CeseDto(cese!.Id, cese.PersonaId, cese.NombramientoId, cese.Motivo, cese.Fecha, cese.NumeroAccionPersonal)),
                ResultadoCese.PersonaInexistente => Results.NotFound(),
                ResultadoCese.FechaInvalida => Invalido("fecha", "La fecha del cese debe ser posterior al inicio del nombramiento vigente."),
                _ => Results.Conflict(new { error = "La persona no tiene un nombramiento vigente a esa fecha o ya fue cesada." }),
            };
        });
    }

    private static async Task<bool> Puede(HttpContext http, ContextoInstitucionPeticion ctx, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return false;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null }
            && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, Recurso, accion);
    }

    private static (Nombramiento? Datos, IResult? Error) Validar(long personaId, NombramientoAlta a, IReloj reloj)
    {
        if (string.IsNullOrWhiteSpace(a.Puesto) || a.Puesto.Trim().Length > 200)
            return (null, Invalido("puesto", "El puesto es obligatorio (m\u00e1ximo 200 caracteres)."));
        if (string.IsNullOrWhiteSpace(a.Clase) || a.Clase.Trim().Length > 200)
            return (null, Invalido("clase", "La clase es obligatoria (m\u00e1ximo 200 caracteres)."));
        if (a.Especialidad?.Length > 200) return (null, Invalido("especialidad", "M\u00e1ximo 200 caracteres."));
        if (string.IsNullOrWhiteSpace(a.Jornada) || a.Jornada.Trim().Length > 50)
            return (null, Invalido("jornada", "La jornada es obligatoria (m\u00e1ximo 50 caracteres)."));
        if (!Enum.TryParse<Condicion>(a.Condicion, true, out var condicion) || !Enum.IsDefined(condicion))
            return (null, Invalido("condicion", "La condici\u00f3n no es v\u00e1lida (Propiedad, Interino, Confianza, PlazoFijo)."));
        if (a.NumeroAccionPersonal?.Length > 100) return (null, Invalido("numeroAccionPersonal", "M\u00e1ximo 100 caracteres."));
        if (a.PlazaId is not { } plazaId || plazaId <= 0)
            return (null, Invalido("plazaId", "La plaza es obligatoria: toda alta ocupa una plaza vacante."));
        var desde = a.VigenciaDesde ?? reloj.HoyCR();
        if (a.VigenciaHasta is { } hasta && hasta <= desde)
            return (null, Invalido("vigenciaHasta", "La vigencia final debe ser posterior a la inicial."));
        return (new Nombramiento
        {
            PersonaId = personaId,
            Puesto = a.Puesto.Trim(),
            Clase = a.Clase.Trim(),
            Especialidad = string.IsNullOrWhiteSpace(a.Especialidad) ? null : a.Especialidad.Trim(),
            UnidadId = a.UnidadId,
            Jornada = a.Jornada.Trim(),
            JornadaId = a.JornadaId,
            Condicion = condicion,
            NumeroAccionPersonal = string.IsNullOrWhiteSpace(a.NumeroAccionPersonal) ? null : a.NumeroAccionPersonal.Trim(),
            VigenciaDesde = desde,
            VigenciaHasta = a.VigenciaHasta,
            PlazaId = plazaId,
        }, null);
    }

    internal static NombramientoDto Dto(Nombramiento n) => new(
        n.Id, n.PersonaId, n.Puesto, n.Clase, n.Especialidad, n.UnidadId, n.Jornada, n.Condicion.ToString(),
        n.NumeroAccionPersonal, n.VigenciaDesde, n.VigenciaHasta, n.JornadaId);

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
