using Gente360.Api.Seguridad;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Configuracion de asistencia por RH (permiso asistencia.configurar): catalogo de jornadas con su horario por dia y
/// asignacion/terminacion de la jornada vigente de una persona. Toda operacion acota por la institucion del contexto.
/// </summary>
public static class AsistenciaConfigEndpoints
{
    public sealed record DiaAlta(DiaSemana DiaSemana, bool EsLaborable, TimeOnly HoraEntrada, TimeOnly HoraSalida,
        TimeOnly? InicioAlmuerzo, TimeOnly? FinAlmuerzo);

    public sealed record JornadaAlta(string? Nombre, string? Codigo, int ToleranciaEntradaMinutos, int ToleranciaSalidaMinutos, List<DiaAlta>? Dias);

    public sealed record JornadaCambio(string? Nombre, int ToleranciaEntradaMinutos, int ToleranciaSalidaMinutos, bool? Activo, List<DiaAlta>? Dias);

    public sealed record AsignarAlta(long JornadaId, DateOnly VigenciaDesde, DateOnly? VigenciaHasta);

    public sealed record TerminarAlta(DateOnly Hasta);

    public sealed record DiaDto(DiaSemana DiaSemana, bool EsLaborable, TimeOnly HoraEntrada, TimeOnly HoraSalida,
        TimeOnly? InicioAlmuerzo, TimeOnly? FinAlmuerzo);

    public sealed record JornadaDto(long Id, string Nombre, string Codigo, int ToleranciaEntradaMinutos, int ToleranciaSalidaMinutos,
        bool Activo, IReadOnlyList<DiaDto> Dias);

    public sealed record AsignacionDto(long Id, long PersonaId, long JornadaId, DateOnly VigenciaDesde, DateOnly? VigenciaHasta);

    private static JornadaDto Dto(Jornada j, IEnumerable<JornadaDia> dias) => new(j.Id, j.Nombre, j.Codigo, j.ToleranciaEntradaMinutos,
        j.ToleranciaSalidaMinutos, j.Activo,
        dias.OrderBy(d => d.DiaSemana).Select(d => new DiaDto(d.DiaSemana, d.EsLaborable, d.HoraEntrada, d.HoraSalida, d.InicioAlmuerzo, d.FinAlmuerzo)).ToList());

    private static AsignacionDto Dto(AsignacionJornada a) => new(a.Id, a.PersonaId, a.JornadaId, a.VigenciaDesde, a.VigenciaHasta);

    private static List<JornadaDia> Dias(IEnumerable<DiaAlta> dias) => dias.Select(d => new JornadaDia
    {
        DiaSemana = d.DiaSemana, EsLaborable = d.EsLaborable, HoraEntrada = d.HoraEntrada, HoraSalida = d.HoraSalida,
        InicioAlmuerzo = d.InicioAlmuerzo, FinAlmuerzo = d.FinAlmuerzo,
    }).ToList();

    private static bool DiasConEnumValido(IEnumerable<DiaAlta> dias) => dias.All(d => Enum.IsDefined(d.DiaSemana));

    /// <summary>Institucion del contexto si el actor autenticado es de ella y puede configurar; null si no (403).</summary>
    private static async Task<long?> ConfiguradorAsync(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return null;
        return http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "asistencia", "configurar") ? inst : null;
    }

    private static IResult Prohibido() => Results.StatusCode(StatusCodes.Status403Forbidden);

    public static void MapAsistenciaConfig(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/asistencia/config").RequireAuthorization();

        g.MapGet("/jornadas", async (HttpContext http, ContextoInstitucionPeticion ctx, IJornadaRepositorio jornadas, CancellationToken ct) =>
        {
            if (await ConfiguradorAsync(http, ctx, ct) is not { } inst) return Prohibido();
            var lista = new List<JornadaDto>();
            foreach (var j in await jornadas.ListarAsync(inst, ct)) lista.Add(Dto(j, await jornadas.DiasAsync(inst, j.Id, ct)));
            return Results.Ok(lista);
        });

        g.MapGet("/jornadas/{id:long}", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IJornadaRepositorio jornadas, CancellationToken ct) =>
        {
            if (await ConfiguradorAsync(http, ctx, ct) is not { } inst) return Prohibido();
            return await jornadas.ObtenerAsync(inst, id, ct) is { } j
                ? Results.Ok(Dto(j, await jornadas.DiasAsync(inst, id, ct)))
                : Results.NotFound();
        });

        g.MapPost("/jornadas", async (JornadaAlta cuerpo, HttpContext http, ContextoInstitucionPeticion ctx, IJornadaRepositorio jornadas, CancellationToken ct) =>
        {
            if (await ConfiguradorAsync(http, ctx, ct) is not { } inst) return Prohibido();
            var nombre = cuerpo.Nombre?.Trim();
            var codigo = cuerpo.Codigo?.Trim();
            if (string.IsNullOrEmpty(nombre) || nombre.Length > 200 || string.IsNullOrEmpty(codigo) || codigo.Length > 50)
                return Results.BadRequest(new { error = "Nombre (m\u00e1x. 200) y c\u00f3digo (m\u00e1x. 50) son obligatorios." });
            if (cuerpo.ToleranciaEntradaMinutos < 0 || cuerpo.ToleranciaSalidaMinutos < 0)
                return Results.BadRequest(new { error = "Las tolerancias no pueden ser negativas." });
            if (cuerpo.Dias is not { Count: > 0 } dias || !DiasConEnumValido(dias))
                return Results.BadRequest(new { error = "Debe indicar el horario de al menos un d\u00eda." });

            var jornada = new Jornada
            {
                Nombre = nombre, Codigo = codigo, ToleranciaEntradaMinutos = cuerpo.ToleranciaEntradaMinutos,
                ToleranciaSalidaMinutos = cuerpo.ToleranciaSalidaMinutos, Activo = true,
            };
            var (res, creada) = await jornadas.CrearAsync(inst, jornada, Dias(dias), ct);
            return res switch
            {
                ResultadoJornada.Ok => Results.Created($"/asistencia/config/jornadas/{creada!.Id}", Dto(creada, await jornadas.DiasAsync(inst, creada.Id, ct))),
                ResultadoJornada.CodigoDuplicado => Results.Conflict(new { error = "Ya existe una jornada con ese c\u00f3digo." }),
                _ => Results.BadRequest(new { error = "Horario inv\u00e1lido: un d\u00eda por jornada, salida posterior a la entrada y almuerzo dentro del horario." }),
            };
        });

        g.MapPut("/jornadas/{id:long}", async (long id, JornadaCambio cuerpo, HttpContext http, ContextoInstitucionPeticion ctx, IJornadaRepositorio jornadas, CancellationToken ct) =>
        {
            if (await ConfiguradorAsync(http, ctx, ct) is not { } inst) return Prohibido();
            var nombre = cuerpo.Nombre?.Trim();
            if (string.IsNullOrEmpty(nombre) || nombre.Length > 200)
                return Results.BadRequest(new { error = "El nombre es obligatorio (m\u00e1x. 200)." });
            if (cuerpo.ToleranciaEntradaMinutos < 0 || cuerpo.ToleranciaSalidaMinutos < 0)
                return Results.BadRequest(new { error = "Las tolerancias no pueden ser negativas." });
            if (cuerpo.Dias is not { Count: > 0 } dias || !DiasConEnumValido(dias))
                return Results.BadRequest(new { error = "Debe indicar el horario de al menos un d\u00eda." });

            var res = await jornadas.ActualizarAsync(inst, id, nombre, cuerpo.ToleranciaEntradaMinutos, cuerpo.ToleranciaSalidaMinutos,
                cuerpo.Activo ?? true, Dias(dias), ct);
            if (res == ResultadoJornada.NoEncontrada) return Results.NotFound();
            if (res != ResultadoJornada.Ok)
                return Results.BadRequest(new { error = "Horario inv\u00e1lido: un d\u00eda por jornada, salida posterior a la entrada y almuerzo dentro del horario." });
            var j = (await jornadas.ObtenerAsync(inst, id, ct))!;
            return Results.Ok(Dto(j, await jornadas.DiasAsync(inst, id, ct)));
        });

        g.MapPost("/personas/{personaId:long}/jornada", async (long personaId, AsignarAlta cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            IAsignacionJornadaRepositorio asignaciones, CancellationToken ct) =>
        {
            if (await ConfiguradorAsync(http, ctx, ct) is not { } inst) return Prohibido();
            var (res, a) = await asignaciones.AsignarAsync(inst, new AsignacionJornada
            {
                PersonaId = personaId, JornadaId = cuerpo.JornadaId, VigenciaDesde = cuerpo.VigenciaDesde, VigenciaHasta = cuerpo.VigenciaHasta,
            }, ct);
            return res switch
            {
                ResultadoAsignacion.Ok => Results.Ok(Dto(a!)),
                ResultadoAsignacion.PersonaInexistente or ResultadoAsignacion.JornadaInexistente => Results.NotFound(),
                ResultadoAsignacion.Solapada => Results.Conflict(new { error = "La persona ya tiene una jornada vigente que se solapa con ese rango." }),
                _ => Results.BadRequest(new { error = "Rango de vigencia inv\u00e1lido: el fin debe ser posterior al inicio." }),
            };
        });

        g.MapPost("/personas/{personaId:long}/jornada/terminar", async (long personaId, TerminarAlta cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            IAsignacionJornadaRepositorio asignaciones, CancellationToken ct) =>
        {
            if (await ConfiguradorAsync(http, ctx, ct) is not { } inst) return Prohibido();
            var (res, a) = await asignaciones.TerminarAsync(inst, personaId, cuerpo.Hasta, ct);
            return res switch
            {
                ResultadoTerminar.Ok => Results.Ok(Dto(a!)),
                ResultadoTerminar.NoEncontrada => Results.NotFound(),
                _ => Results.BadRequest(new { error = "La fecha de fin debe ser posterior al inicio de la asignaci\u00f3n." }),
            };
        });
    }
}
