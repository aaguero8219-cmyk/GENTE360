using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Acciones de personal: proponer, seguimiento, detalle con cadena y cancelacion. SIN permiso de catalogo: se gatea por
/// poblacion (la jefatura propone sobre su poblacion; el admin de institucion sobre toda la institucion).
/// </summary>
public static class AccionesPersonalEndpoints
{
    public sealed record AccionAlta(
        long? PersonaId, long? TipoAccionPersonalId, string? Puesto, string? Clase, string? Especialidad, long? UnidadId,
        string? Jornada, string? Condicion, DateOnly? FechaEfectiva, string? NumeroAccionPersonal, string? Justificacion,
        DateOnly? VigenciaHastaDestino = null, long? PlazaIdDestino = null);

    public sealed record PasoCadenaDto(int Orden, long AprobadorPersonaId, string Estado, DateTimeOffset? Fecha, string? Motivo);

    public sealed record SolicitudDto(
        long Id, long PersonaId, long TipoAccionPersonalId, string Puesto, string Clase, string? Especialidad, long? UnidadId,
        string Jornada, string Condicion, DateOnly FechaEfectiva, string? NumeroAccionPersonal, string? Justificacion,
        string Estado, int NivelActual, long SolicitadoPor, DateTimeOffset FechaCreacion, DateTimeOffset? FechaResolucion,
        string? MotivoRechazo, long? NombramientoResultanteId, DateOnly? VigenciaHastaDestino = null, long? PlazaIdDestino = null);

    public sealed record DetalleDto(SolicitudDto Solicitud, IReadOnlyList<PasoCadenaDto> Cadena);

    public sealed record MotivoRechazo(string? Motivo);

    public sealed record TipoAccionLista(long Id, string Nombre, string Codigo, string Clase);

    public static void MapAccionesPersonal(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/acciones-personal").RequireAuthorization();

        g.MapGet("/tipos-accion", async (ContextoInstitucionPeticion ctx, ITipoAccionPersonalRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ctx.InstitucionId!.Value, true, ct))
                .Select(t => new TipoAccionLista(t.Id, t.Nombre, t.Codigo, t.Clase.ToString())).ToList()));

        g.MapPost("/", async (AccionAlta a, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IAlcancePoblacion alcance, ITipoAccionPersonalRepositorio tipos, ITipoAprobacionRepositorio aprobaciones,
            INombramientoRepositorio nombramientos, ISolicitudAccionPersonalRepositorio solicitudes, IReloj reloj, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);

            var (destino, error) = Validar(a);
            if (error is not null) return error;

            // GATE DE POBLACION: fuera de alcance (o persona inexistente) responde 404, sin revelar existencia.
            if (await personas.ObtenerAsync(inst, destino!.PersonaId, ct) is null
                || (!ActorHelper.EsAdminInstitucion(actor)
                    && !await AlcanceHelper.EnAlcanceAsync(actor, inst, destino.PersonaId, personas, alcance, ct)))
                return Results.NotFound();

            var tipo = await tipos.ObtenerAsync(inst, destino.TipoAccionPersonalId, ct);
            if (tipo is null || !tipo.Activo) return Invalido("tipoAccionPersonalId", "El tipo de acci\u00f3n no existe o est\u00e1 inactivo.");
            var cadena = await aprobaciones.ObtenerAsync(inst, tipo.TipoAprobacionId, ct);
            if (cadena is null || cadena.Value.Pasos.Count == 0)
                return Results.Conflict(new { error = "El tipo de aprobaci\u00f3n del tipo de acci\u00f3n no tiene pasos." });

            // La pr\u00f3rroga debe traer el nuevo fin de vigencia (400, igual que cualquier campo obligatorio faltante).
            if (tipo.Clase == ClaseMovimiento.Prorroga && destino.VigenciaHastaDestino is null)
                return Invalido("vigenciaHastaDestino", "La pr\u00f3rroga exige la nueva fecha de fin de vigencia.");

            var vigente = await nombramientos.VigenteEnAsync(inst, destino.PersonaId, reloj.HoyCR(), ct);
            var (ok, mensaje) = ReglasMovimiento.Validar(tipo.Clase, destino, vigente);
            if (!ok) return Results.Conflict(new { error = mensaje });

            destino.InstitucionId = inst;
            destino.Estado = EstadoSolicitudAccion.EnAprobacion;
            destino.NivelActual = 1;
            destino.SolicitadoPor = actor.Id;
            destino.FechaCreacion = DateTimeOffset.UtcNow;
            try
            {
                await solicitudes.CrearAsync(destino, actor.Id, ct);
            }
            catch (InvalidOperationException)
            {
                // carrera con la configuraci\u00f3n: el tipo de aprobaci\u00f3n se qued\u00f3 sin pasos entre la verificaci\u00f3n y el snapshot
                return Results.Conflict(new { error = "El tipo de aprobaci\u00f3n del tipo de acci\u00f3n no tiene pasos." });
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
            {
                return Invalido("unidadId", "La unidad no existe en esta instituci\u00f3n.");
            }
            return Results.Created($"/acciones-personal/{destino.Id}", Dto(destino));
        });

        // Seguimiento: el proponente ve las suyas; el admin de institucion, las de toda la institucion.
        g.MapGet("/", async (string? estado, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            EstadoSolicitudAccion? filtro = null;
            if (!string.IsNullOrWhiteSpace(estado))
            {
                if (!Enum.TryParse<EstadoSolicitudAccion>(estado.Trim(), true, out var e) || !Enum.IsDefined(e) || int.TryParse(estado, out _))
                    return Invalido("estado", "El estado no es v\u00e1lido.");
                filtro = e;
            }
            IReadOnlyList<SolicitudAccionPersonal> lista;
            if (ActorHelper.EsAdminInstitucion(actor)) lista = await solicitudes.ListarPorInstitucionAsync(inst, filtro, ct);
            else
            {
                lista = await solicitudes.ListarPorProponenteAsync(inst, actor.Id, ct);
                if (filtro is { } f) lista = lista.Where(s => s.Estado == f).ToList();
            }
            return Results.Ok(lista.Select(Dto).ToList());
        });

        g.MapGet("/{id:long}", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            // Visible para el proponente, el admin o un aprobador de la cadena; el resto no ve que exista.
            var esAprobador = actor.PersonaId is { } pid && det.Cadena.Any(c => c.AprobadorPersonaId == pid);
            if (!ActorHelper.EsAdminInstitucion(actor) && det.Solicitud.SolicitadoPor != actor.Id && !esAprobador)
                return Results.NotFound();
            return Results.Ok(new DetalleDto(Dto(det.Solicitud),
                det.Cadena.OrderBy(c => c.Orden).ThenBy(c => c.AprobadorPersonaId)
                    .Select(c => new PasoCadenaDto(c.Orden, c.AprobadorPersonaId, c.Estado.ToString(), c.Fecha, c.Motivo)).ToList()));
        });

        g.MapPost("/{id:long}/cancelar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            if (det.Solicitud.SolicitadoPor != actor.Id && !ActorHelper.EsAdminInstitucion(actor)) return Results.NotFound();
            return await solicitudes.CancelarAsync(inst, id, actor.Id, ct) switch
            {
                ResultadoResolucionAccion.Resuelta => Results.NoContent(),
                ResultadoResolucionAccion.NoEncontrada => Results.NotFound(),
                _ => Results.Conflict(new { error = "Solo se puede cancelar una acci\u00f3n de personal en aprobaci\u00f3n." }),
            };
        });

        // Bandeja (auth, sin permiso): el aprobador del NIVEL ACTUAL ve lo que le toca; el admin de institucion ve todo EnAprobacion.
        g.MapGet("/bandeja", async (int? pagina, int? tamano, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var esAdmin = ActorHelper.EsAdminInstitucion(actor);
            if (!esAdmin && actor.PersonaId is null) return Results.Ok(new { items = Array.Empty<ItemBandejaAccion>(), total = 0 });
            var (items, total) = await solicitudes.BandejaAsync(inst, actor.PersonaId, esAdmin,
                Math.Max(pagina ?? 1, 1), Math.Clamp(tamano ?? 20, 1, 100), ct);
            return Results.Ok(new { items, total });
        });

        g.MapPost("/{id:long}/aprobar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            if (Elegibilidad(actor, det) is { } err) return err;
            return await Finalizar(await solicitudes.AprobarAsync(inst, id, actor.PersonaId, actor.Id, ct), inst, id, solicitudes, ct);
        });

        g.MapPost("/{id:long}/rechazar", async (long id, MotivoRechazo? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            if (Elegibilidad(actor, det) is { } err) return err;
            var motivo = cuerpo?.Motivo?.Trim();
            if (string.IsNullOrEmpty(motivo) || motivo.Length > 1000)
                return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
            return await Finalizar(await solicitudes.RechazarAsync(inst, id, actor.PersonaId, actor.Id, motivo, ct), inst, id, solicitudes, ct);
        });
    }

    /// <summary>
    /// Elegibilidad para resolver (aprobar/rechazar): admin de institucion (bypass) o aprobador del NIVEL ACTUAL.
    /// Quien no es admin ni esta en la cadena no debe saber que existe (404); quien esta pero no en el nivel actual, 403.
    /// Separacion de deberes: nadie resuelve la accion que propuso (409). Devuelve el error, o null si es elegible.
    /// </summary>
    private static IResult? Elegibilidad(Usuario actor, SolicitudAccionDetalle det)
    {
        var s = det.Solicitud;
        if (!ActorHelper.EsAdminInstitucion(actor))
        {
            if (actor.PersonaId is not { } pid || !det.Cadena.Any(c => c.AprobadorPersonaId == pid)) return Results.NotFound();
            if (!det.Cadena.Any(c => c.Orden == s.NivelActual && c.AprobadorPersonaId == pid && c.Estado == EstadoPasoAprobacion.Pendiente))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        if (s.Estado != EstadoSolicitudAccion.EnAprobacion)
            return Results.Conflict(new { error = "La acci\u00f3n de personal no est\u00e1 en aprobaci\u00f3n." });
        if (s.SolicitadoPor == actor.Id)
            return Results.Conflict(new { error = "Separaci\u00f3n de deberes: no se puede resolver la acci\u00f3n que uno mismo propuso." });
        return null;
    }

    private static async Task<IResult> Finalizar(ResultadoResolucionAccion resultado, long inst, long id,
        ISolicitudAccionPersonalRepositorio solicitudes, CancellationToken ct) => resultado switch
        {
            ResultadoResolucionAccion.Resuelta => await solicitudes.ObtenerAsync(inst, id, ct) is { } det
                ? Results.Ok(new DetalleDto(Dto(det.Solicitud), det.Cadena.OrderBy(c => c.Orden).ThenBy(c => c.AprobadorPersonaId)
                    .Select(c => new PasoCadenaDto(c.Orden, c.AprobadorPersonaId, c.Estado.ToString(), c.Fecha, c.Motivo)).ToList()))
                : Results.NoContent(),
            ResultadoResolucionAccion.NoEncontrada => Results.NotFound(),
            ResultadoResolucionAccion.SinVigenteAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: no hay nombramiento vigente a la fecha efectiva." }),
            ResultadoResolucionAccion.RangoVacioAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la fecha efectiva deja un rango vac\u00edo en el nombramiento vigente." }),
            ResultadoResolucionAccion.TraslapeAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: el nombramiento resultante se traslapa con otro." }),
            ResultadoResolucionAccion.PlazaInvalidaAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la plaza destino no existe, no est\u00e1 activa o no calza con el nombramiento." }),
            ResultadoResolucionAccion.PlazaOcupadaAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la plaza destino ya est\u00e1 ocupada por un nombramiento vigente." }),
            _ => Results.Conflict(new { error = "La acci\u00f3n de personal no permite esta operaci\u00f3n en su estado actual." }),
        };

    public static SolicitudDto Dto(SolicitudAccionPersonal s) => new(
        s.Id, s.PersonaId, s.TipoAccionPersonalId, s.Puesto, s.Clase, s.Especialidad, s.UnidadId, s.Jornada,
        s.Condicion.ToString(), s.FechaEfectiva, s.NumeroAccionPersonal, s.Justificacion, s.Estado.ToString(), s.NivelActual,
        s.SolicitadoPor, s.FechaCreacion, s.FechaResolucion, s.MotivoRechazo, s.NombramientoResultanteId, s.VigenciaHastaDestino, s.PlazaIdDestino);

    private static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    private static (SolicitudAccionPersonal? Destino, IResult? Error) Validar(AccionAlta a)
    {
        if (a.PersonaId is null) return (null, Invalido("personaId", "La persona es obligatoria."));
        if (a.TipoAccionPersonalId is null) return (null, Invalido("tipoAccionPersonalId", "El tipo de acci\u00f3n es obligatorio."));
        if (string.IsNullOrWhiteSpace(a.Puesto) || a.Puesto.Trim().Length > 200)
            return (null, Invalido("puesto", "El puesto es obligatorio (m\u00e1ximo 200 caracteres)."));
        if (string.IsNullOrWhiteSpace(a.Clase) || a.Clase.Trim().Length > 200)
            return (null, Invalido("clase", "La clase es obligatoria (m\u00e1ximo 200 caracteres)."));
        if (a.Especialidad?.Length > 200) return (null, Invalido("especialidad", "M\u00e1ximo 200 caracteres."));
        if (string.IsNullOrWhiteSpace(a.Jornada) || a.Jornada.Trim().Length > 50)
            return (null, Invalido("jornada", "La jornada es obligatoria (m\u00e1ximo 50 caracteres)."));
        if (!Enum.TryParse<Condicion>(a.Condicion, true, out var condicion) || !Enum.IsDefined(condicion) || int.TryParse(a.Condicion, out _))
            return (null, Invalido("condicion", "La condici\u00f3n no es v\u00e1lida (Propiedad, Interino, Confianza, PlazoFijo)."));
        if (a.FechaEfectiva is null) return (null, Invalido("fechaEfectiva", "La fecha efectiva es obligatoria."));
        if (a.NumeroAccionPersonal?.Length > 100) return (null, Invalido("numeroAccionPersonal", "M\u00e1ximo 100 caracteres."));
        if (a.Justificacion?.Length > 1000) return (null, Invalido("justificacion", "M\u00e1ximo 1000 caracteres."));
        if (a.VigenciaHastaDestino is { } vh && vh <= a.FechaEfectiva.Value)
            return (null, Invalido("vigenciaHastaDestino", "La vigencia hasta debe ser posterior a la fecha efectiva."));
        // El nombramiento destino debe ocupar una plaza (decision Inc 11): obligatoria al proponer, se valida al aplicar.
        if (a.PlazaIdDestino is null)
            return (null, Invalido("plazaIdDestino", "La plaza destino es obligatoria."));
        return (new SolicitudAccionPersonal
        {
            PersonaId = a.PersonaId.Value,
            TipoAccionPersonalId = a.TipoAccionPersonalId.Value,
            Puesto = a.Puesto.Trim(),
            Clase = a.Clase.Trim(),
            Especialidad = string.IsNullOrWhiteSpace(a.Especialidad) ? null : a.Especialidad.Trim(),
            UnidadId = a.UnidadId,
            Jornada = a.Jornada.Trim(),
            Condicion = condicion,
            FechaEfectiva = a.FechaEfectiva.Value,
            VigenciaHastaDestino = a.VigenciaHastaDestino,
            PlazaIdDestino = a.PlazaIdDestino,
            NumeroAccionPersonal = string.IsNullOrWhiteSpace(a.NumeroAccionPersonal) ? null : a.NumeroAccionPersonal.Trim(),
            Justificacion = string.IsNullOrWhiteSpace(a.Justificacion) ? null : a.Justificacion.Trim(),
        }, null);
    }
}
