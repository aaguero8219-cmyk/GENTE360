using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Horas extra: la jefatura solicita para un funcionario de su poblacion. La jefatura (proponente) se deriva
/// del actor autenticado, nunca del cuerpo. Solicitar no usa permiso: se gatea por poblacion.
/// </summary>
public static class HorasExtraEndpoints
{
    public sealed record LineaAltaDto(DateOnly Fecha, decimal Horas);
    public sealed record SolicitudAlta(long PersonaId, string? Justificacion, IReadOnlyList<LineaAltaDto>? Lineas);

    public sealed record SolicitudDto(long Id, long PersonaId, long? UnidadId, long ProponentePersonaId, string Justificacion,
        EstadoSolicitudHoraExtra Estado, int NivelActual, decimal TotalHoras, decimal CostoEstimadoTotal,
        decimal SalarioBaseSnapshot, int DivisorSnapshot, DateTimeOffset FechaCreacion);

    public sealed record LineaDto(long Id, DateOnly Fecha, decimal Horas, TipoHoraExtra Tipo, decimal FactorAplicado,
        decimal CostoEstimado, bool ExcedeTope);

    public sealed record PasoDto(long Id, int Orden, long AprobadorPersonaId, EstadoPasoAprobacionHE Estado,
        long? ResueltoPor, DateTimeOffset? Fecha, string? Motivo);

    public sealed record DetalleDto(SolicitudDto Solicitud, IReadOnlyList<LineaDto> Lineas, IReadOnlyList<PasoDto> Cadena);

    private static SolicitudDto Dto(SolicitudHoraExtra s) => new(s.Id, s.PersonaId, s.UnidadId, s.ProponentePersonaId,
        s.Justificacion, s.Estado, s.NivelActual, s.TotalHoras, s.CostoEstimadoTotal, s.SalarioBaseSnapshot,
        s.DivisorSnapshot, s.FechaCreacion);

    private static DetalleDto Dto(SolicitudHoraExtraDetalle d) => new(Dto(d.Cabecera),
        d.Lineas.Select(l => new LineaDto(l.Id, l.Fecha, l.Horas, l.Tipo, l.FactorAplicado, l.CostoEstimado, l.ExcedeTope)).ToList(),
        d.Cadena.Select(p => new PasoDto(p.Id, p.Orden, p.AprobadorPersonaId, p.Estado, p.ResueltoPor, p.Fecha, p.Motivo)).ToList());

    public sealed record LineaEstimadaDto(DateOnly Fecha, decimal Horas, TipoHoraExtra Tipo, decimal FactorAplicado,
        decimal CostoEstimado, bool ExcedeTope);

    /// <summary>Vista previa sin persistir. SinSalarioBase = true: no hay salario base vigente (no se muestran costos).</summary>
    public sealed record EstimacionDto(bool SinSalarioBase, IReadOnlyList<LineaEstimadaDto> Lineas, decimal TotalHoras,
        decimal CostoEstimadoTotal);

    public sealed record MotivoRechazo(string? Motivo);

    /// <summary>
    /// Elegibilidad para resolver (aprobar/rechazar): admin de institucion (bypass) o aprobador del NIVEL ACTUAL.
    /// Quien no esta en la cadena no debe saber que existe (404); en la cadena pero no en el nivel actual, 403.
    /// El proponente nunca resuelve (separacion de deberes, 403). Devuelve el error o, si es elegible, la persona
    /// cuyo paso se marca (el admin sin paso propio marca uno pendiente del nivel, que no sea el del proponente).
    /// </summary>
    private static IResult? Elegibilidad(Usuario actor, SolicitudHoraExtraDetalle det, out long? personaPaso)
    {
        personaPaso = actor.PersonaId;
        var s = det.Cabecera;
        var esAdmin = ActorHelper.EsAdminInstitucion(actor);
        // El proponente conoce su solicitud: no se oculta (404) sino que se le niega resolverla.
        if (actor.PersonaId is { } prop && prop == s.ProponentePersonaId) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (!esAdmin && (actor.PersonaId is not { } pid || !det.Cadena.Any(c => c.AprobadorPersonaId == pid)))
            return Results.NotFound();
        if (s.Estado != EstadoSolicitudHoraExtra.EnAprobacion)
            return Results.Conflict(new { error = "La solicitud de horas extra no est\u00e1 en aprobaci\u00f3n." });
        var delNivel = det.Cadena.Where(c => c.Orden == s.NivelActual && c.Estado == EstadoPasoAprobacionHE.Pendiente).ToList();
        if (actor.PersonaId is { } yo && delNivel.Any(c => c.AprobadorPersonaId == yo)) return null;
        if (!esAdmin) return Results.StatusCode(StatusCodes.Status403Forbidden);
        personaPaso = delNivel.Select(c => (long?)c.AprobadorPersonaId).FirstOrDefault(p => p != s.ProponentePersonaId);
        return personaPaso is null ? Results.StatusCode(StatusCodes.Status403Forbidden) : null;
    }

    private static async Task<IResult> Finalizar(ResultadoResolucionHE r, long inst, long id, ISolicitudHoraExtraRepositorio repo,
        CancellationToken ct) => r switch
        {
            ResultadoResolucionHE.Resuelta => await repo.ObtenerAsync(inst, id, ct) is { } det ? Results.Ok(Dto(det)) : Results.NoContent(),
            ResultadoResolucionHE.NoEncontrada => Results.NotFound(),
            ResultadoResolucionHE.NoEsAprobador => Results.StatusCode(StatusCodes.Status403Forbidden),
            _ => Results.Conflict(new { error = "La solicitud de horas extra no est\u00e1 en aprobaci\u00f3n." }),
        };

    private static IResult Invalido(string campo, string mensaje) =>
        Results.BadRequest(new { error = mensaje, campo });

    public static void MapHorasExtra(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/horas-extra").RequireAuthorization();

        g.MapPost("", async (SolicitudAlta a, HttpContext http, ContextoInstitucionPeticion ctx, ISolicitudHoraExtraRepositorio repo,
            INombramientoRepositorio nombramientos, IAlcancePoblacion alcance, IReloj reloj, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } proponente)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });

            // Gate por poblacion: la persona objetivo debe estar en el alcance del actor (admin/total pasa).
            var visible = await alcance.ResolverAsync(actor, inst, ct);
            if (!visible.EsTotal)
            {
                var nom = await nombramientos.VigenteEnAsync(inst, a.PersonaId, reloj.HoyCR(), ct);
                if (!visible.Permite(nom?.UnidadId)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (string.IsNullOrWhiteSpace(a.Justificacion))
                return Invalido("justificacion", "La justificaci\u00f3n es obligatoria.");
            if (a.Lineas is not { Count: > 0 })
                return Invalido("lineas", "Debe indicar al menos una l\u00ednea (fecha y horas).");
            var hoy = reloj.HoyCR();
            if (a.Lineas.Any(l => l.Fecha < hoy))
                return Invalido("lineas", "No se pueden solicitar horas extra en fechas pasadas.");
            if (a.Lineas.Any(l => l.Horas <= 0))
                return Invalido("lineas", "Las horas de cada l\u00ednea deben ser mayores que cero.");
            if (a.Justificacion.Trim().Length > 1000)
                return Invalido("justificacion", "La justificaci\u00f3n no puede superar los 1000 caracteres.");
            if (a.Lineas.Any(l => l.Horas > 24))
                return Invalido("lineas", "Las horas de una l\u00ednea no pueden superar 24.");
            if (a.Lineas.Any(l => decimal.Round(l.Horas, 2) != l.Horas))
                return Invalido("lineas", "Las horas admiten como m\u00e1ximo 2 decimales.");

            var (res, id) = await repo.CrearAsync(inst, a.PersonaId, proponente, a.Justificacion.Trim(),
                a.Lineas.Select(l => new LineaAlta(l.Fecha, l.Horas)).ToList(), actor.Id, ct);
            switch (res)
            {
                case ResultadoCrearHE.Creada:
                    var det = await repo.ObtenerAsync(inst, id!.Value, ct);
                    return Results.Created($"/horas-extra/{id}", Dto(det!));
                case ResultadoCrearHE.SinSalarioBase:
                    return Results.Conflict(new { error = "El funcionario no tiene un nombramiento vigente con plaza y salario base definido." });
                case ResultadoCrearHE.PersonaInexistente:
                    return Results.NotFound(new { error = "El funcionario no existe." });
                case ResultadoCrearHE.FechaRepetida:
                    return Invalido("lineas", "No puede repetirse una fecha en las l\u00edneas.");
                case ResultadoCrearHE.FechaPasada:
                    return Invalido("lineas", "No se pueden solicitar horas extra en fechas pasadas.");
                default:
                    return Invalido("lineas", "Debe indicar al menos una l\u00ednea (fecha y horas).");
            }
        });

        // Vista previa (no persiste): mismo gating y poblacion que crear; reutiliza el calculo de CrearAsync.
        g.MapPost("/estimar", async (SolicitudAlta a, HttpContext http, ContextoInstitucionPeticion ctx, ISolicitudHoraExtraRepositorio repo,
            INombramientoRepositorio nombramientos, IAlcancePoblacion alcance, IReloj reloj, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is null)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });

            var visible = await alcance.ResolverAsync(actor, inst, ct);
            if (!visible.EsTotal)
            {
                var nom = await nombramientos.VigenteEnAsync(inst, a.PersonaId, reloj.HoyCR(), ct);
                if (!visible.Permite(nom?.UnidadId)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (a.Lineas is not { Count: > 0 })
                return Invalido("lineas", "Debe indicar al menos una l\u00ednea (fecha y horas).");
            if (a.Lineas.Any(l => l.Fecha < reloj.HoyCR()))
                return Invalido("lineas", "No se pueden solicitar horas extra en fechas pasadas.");
            if (a.Lineas.Any(l => l.Horas <= 0 || l.Horas > 24 || decimal.Round(l.Horas, 2) != l.Horas))
                return Invalido("lineas", "Las horas de cada l\u00ednea deben ser mayores que cero, hasta 24 y con m\u00e1ximo 2 decimales.");

            var e = await repo.EstimarAsync(inst, a.PersonaId, a.Lineas.Select(l => new LineaAlta(l.Fecha, l.Horas)).ToList(), ct);
            return e.Resultado switch
            {
                ResultadoCrearHE.Creada => Results.Ok(new EstimacionDto(false,
                    e.Lineas.Select(l => new LineaEstimadaDto(l.Fecha, l.Horas, l.Tipo, l.FactorAplicado, l.CostoEstimado, l.ExcedeTope)).ToList(),
                    e.TotalHoras, e.CostoEstimadoTotal)),
                ResultadoCrearHE.SinSalarioBase => Results.Ok(new EstimacionDto(true, [], a.Lineas.Sum(l => l.Horas), 0m)),
                ResultadoCrearHE.PersonaInexistente => Results.NotFound(new { error = "El funcionario no existe." }),
                ResultadoCrearHE.FechaRepetida => Invalido("lineas", "No puede repetirse una fecha en las l\u00edneas."),
                _ => Invalido("lineas", "Debe indicar al menos una l\u00ednea (fecha y horas)."),
            };
        });

        g.MapGet("", async (EstadoSolicitudHoraExtra? estado, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudHoraExtraRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (ActorHelper.EsAdminInstitucion(actor))
                return Results.Ok((await repo.ListarPorInstitucionAsync(inst, estado, ct)).Select(Dto));
            if (actor.PersonaId is not { } persona)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            var propias = await repo.ListarPorProponenteAsync(inst, persona, estado, ct);
            return Results.Ok(propias.Select(Dto));
        });

        g.MapGet("/{id:long}", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudHoraExtraRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var det = await repo.ObtenerAsync(inst, id, ct);
            if (det is null) return Results.NotFound();
            // Visible para: admin, la jefatura proponente, el funcionario beneficiado y los aprobadores de su cadena.
            var yo = actor.PersonaId;
            var permitido = ActorHelper.EsAdminInstitucion(actor)
                || (yo is { } p && (det.Cabecera.ProponentePersonaId == p || det.Cabecera.PersonaId == p
                    || det.Cadena.Any(c => c.AprobadorPersonaId == p)));
            return permitido ? Results.Ok(Dto(det)) : Results.NotFound();
        });

        // Bandeja (auth, sin permiso): el aprobador del NIVEL ACTUAL ve lo que le toca; el admin ve todo EnAprobacion.
        g.MapGet("/bandeja", async (int? pagina, int? tamano, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudHoraExtraRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var esAdmin = ActorHelper.EsAdminInstitucion(actor);
            if (!esAdmin && actor.PersonaId is null) return Results.Ok(new { items = Array.Empty<ItemBandejaHE>(), total = 0 });
            var (items, total) = await repo.BandejaAsync(inst, actor.PersonaId, esAdmin,
                Math.Max(pagina ?? 1, 1), Math.Clamp(tamano ?? 20, 1, 100), ct);
            return Results.Ok(new { items, total });
        });

        g.MapPost("/{id:long}/aprobar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudHoraExtraRepositorio repo, IVerificadorStepUp stepUp, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await repo.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            if (Elegibilidad(actor, det, out var persona) is { } err) return err;
            if (await stepUp.VerificarAsync(http, actor, inst, "horas_extra", id, ct) is { } errStepUp) return errStepUp;
            return await Finalizar(await repo.AprobarAsync(inst, id, persona, actor.Id, ct), inst, id, repo, ct);
        });

        g.MapPost("/{id:long}/rechazar", async (long id, MotivoRechazo? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudHoraExtraRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await repo.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            // La elegibilidad (404/403/409) va ANTES del motivo: un actor no elegible no obtiene oraculo por el motivo.
            if (Elegibilidad(actor, det, out var persona) is { } err) return err;
            var motivo = cuerpo?.Motivo?.Trim();
            if (string.IsNullOrEmpty(motivo) || motivo.Length > 1000)
                return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
            return await Finalizar(await repo.RechazarAsync(inst, id, persona, actor.Id, motivo, ct), inst, id, repo, ct);
        });

        g.MapPost("/{id:long}/cancelar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudHoraExtraRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await repo.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            var esProponente = actor.PersonaId is { } p && det.Cabecera.ProponentePersonaId == p;
            if (!esProponente && !ActorHelper.EsAdminInstitucion(actor)) return Results.NotFound();
            return await repo.CancelarAsync(inst, id, actor.Id, ct) switch
            {
                ResultadoResolucionHE.Resuelta => Results.NoContent(),
                ResultadoResolucionHE.NoEncontrada => Results.NotFound(),
                _ => Results.Conflict(new { error = "Solo se puede cancelar una solicitud de horas extra en aprobaci\u00f3n." }),
            };
        });

        // Reporte: resumen de horas y costo por persona y unidad (solo solicitudes Aprobada; costo = snapshot por linea).
        g.MapGet("/reportes/resumen", async (DateOnly? desde, DateOnly? hasta, HttpContext http, ContextoInstitucionPeticion ctx,
            IAutorizacion autorizacion, ISolicitudHoraExtraRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
                || !autorizacion.Puede(actor, "horas-extra", "ver"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (desde is null || hasta is null) return Invalido("rango", "Debe indicar las fechas desde y hasta.");
            if (hasta < desde) return Invalido("rango", "La fecha hasta no puede ser anterior a la fecha desde.");
            if (hasta.Value.DayNumber - desde.Value.DayNumber > 366)
                return Invalido("rango", "El rango no puede superar 366 d\u00edas.");
            return Results.Ok(await repo.ResumenAsync(inst, desde.Value, hasta.Value, ct));
        });
    }
}
