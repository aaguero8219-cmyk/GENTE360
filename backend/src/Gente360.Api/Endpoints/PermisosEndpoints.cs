using Gente360.Dominio.Organigrama;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Permisos;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Permisos y licencias, lado RH: saldos por tipo, solicitudes de una persona, alta y cancelacion.
/// La creacion usa el helper compartido <see cref="CrearSolicitudPermisoAsync"/> (tambien lo usa el autoservicio).
/// </summary>
public static class PermisosEndpoints
{
    public sealed record SolicitudPermisoAlta(long? TipoPermisoId, DateOnly? FechaDesde, DateOnly? FechaHasta,
        DateOnly? Fecha, TimeOnly? HoraInicio, TimeOnly? HoraFin, string? Justificacion);

    public sealed record SolicitudPermisoDto(long Id, long PersonaId, long TipoPermisoId, DateOnly? FechaDesde, DateOnly? FechaHasta,
        DateOnly? Fecha, TimeOnly? HoraInicio, TimeOnly? HoraFin, decimal Cantidad, string? Justificacion, string Estado,
        long SolicitadoPor, long? ResueltoPor, DateTimeOffset? FechaResolucion, string? MotivoResolucion, DateTimeOffset FechaCreacion);

    public sealed record MotivoRechazo(string? Motivo);

    public sealed record SaldoTipoDto(long TipoPermisoId, string Nombre, string Codigo, bool ConGoce, string Unidad,
        decimal? Tope, decimal Consumido, decimal? Disponible, bool TieneTope);

    public static void MapPermisos(this IEndpointRouteBuilder app)
    {
        app.MapGet("/personas/{id:long}/permisos/saldos", async (long id, int? anio, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, ITipoPermisoRepositorio tipos,
            ISaldoPermisosServicio saldos, IReloj reloj, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, "personas", "ver", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            var a = anio ?? reloj.HoyCR().Year;
            var lista = new List<SaldoTipoDto>();
            foreach (var t in await tipos.ListarAsync(inst, true, ct))
            {
                var s = await saldos.CalcularAsync(inst, id, t.Id, a, ct);
                lista.Add(new SaldoTipoDto(t.Id, t.Nombre, t.Codigo, t.ConGoce, s.Unidad.ToString(), s.Tope, s.Consumido, s.Disponible, s.TieneTope));
            }
            return Results.Ok(lista);
        }).RequireAuthorization();

        app.MapGet("/personas/{id:long}/permisos", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, ISolicitudPermisoRepositorio solicitudes, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, "personas", "ver", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            return Results.Ok((await solicitudes.ListarDePersonaAsync(inst, id, ct)).Select(Dto).ToList());
        }).RequireAuthorization();

        app.MapPost("/personas/{id:long}/permisos", async (long id, SolicitudPermisoAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, ITipoPermisoRepositorio tipos,
            ISolicitudPermisoRepositorio solicitudes, ISaldoPermisosServicio saldos, IFeriadoRepositorio feriados,
            IReloj reloj, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, "expediente", "editar", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            var (s, error) = await CrearSolicitudPermisoAsync(inst, id, actor.Id, a, tipos, solicitudes, saldos, feriados, reloj, ct);
            if (error is not null) return error;
            return Results.Created($"/personas/{id}/permisos", Dto(s!));
        }).RequireAuthorization();

        app.MapPost("/personas/{id:long}/permisos/{sid:long}/cancelar", async (long id, long sid, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, ISolicitudPermisoRepositorio solicitudes, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, "expediente", "editar", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            if (await solicitudes.ObtenerAsync(inst, sid, ct) is not { } s || s.PersonaId != id) return Results.NotFound();
            if (s.Estado is not (EstadoSolicitudPermiso.Solicitada or EstadoSolicitudPermiso.Aprobada))
                return Results.Conflict(new { error = $"Solo se puede cancelar una solicitud Solicitada o Aprobada (estado actual: {s.Estado})." });
            s.Estado = EstadoSolicitudPermiso.Cancelada;
            s.ResueltoPor = actor.Id;
            s.FechaResolucion = DateTimeOffset.UtcNow;
            // Si la aprobacion genero un periodo no computable, se elimina en la misma transaccion (revierte el efecto en antiguedad).
            await solicitudes.ResolverAsync(s, "permiso_solicitud_cancelada", actor.Id, null, eliminarPeriodoLigado: true, ct);
            return Results.Ok(Dto(s));
        }).RequireAuthorization();

        app.MapGet("/permisos/bandeja", async (int? pagina, int? tamano, HttpContext http, ContextoInstitucionPeticion ctx,
            IAlcancePoblacion alcance, ISolicitudPermisoRepositorio solicitudes, IServicioAprobacionJerarquica aprobacion, CancellationToken ct) =>
        {
            if (await ActorAutenticado(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            var designadas = await aprobacion.UnidadesAprobablesAsync(actor, inst, ct);
            var central = http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "permisos", "aprobar")
                ? await alcance.ResolverAsync(actor, inst, ct) : null;
            if (designadas.Count == 0 && central is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var (items, total) = await solicitudes.BandejaAsync(inst, designadas, central,
                Math.Max(pagina ?? 1, 1), Math.Clamp(tamano ?? 20, 1, 100), ct);
            return Results.Ok(new { items, total });
        }).RequireAuthorization();

        app.MapPost("/permisos/{id:long}/aprobar", (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudPermisoRepositorio solicitudes, IPersonaRepositorio personas, ITipoPermisoRepositorio tipos,
            IServicioAprobacionJerarquica aprobacion, IVerificadorStepUp stepUp, CancellationToken ct) =>
            Resolver(id, aprobar: true, null, http, ctx, solicitudes, personas, tipos, aprobacion, ct, stepUp)).RequireAuthorization();

        app.MapPost("/permisos/{id:long}/rechazar", (long id, MotivoRechazo? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudPermisoRepositorio solicitudes, IPersonaRepositorio personas, ITipoPermisoRepositorio tipos,
            IServicioAprobacionJerarquica aprobacion, CancellationToken ct) =>
            Resolver(id, aprobar: false, cuerpo?.Motivo, http, ctx, solicitudes, personas, tipos, aprobacion, ct)).RequireAuthorization();
    }

    // NOTA de concurrencia: validar el estado y guardar no es atomico; dos resoluciones simultaneas de la misma solicitud
    // podrian pasar ambas la verificacion y gana la ultima escritura (misma brecha aceptada en Vacaciones y atestados).
    // El efecto en antiguedad (periodo no computable) y la solicitud si se guardan juntos, en una sola transaccion.
    private static async Task<IResult> Resolver(long id, bool aprobar, string? motivo, HttpContext http, ContextoInstitucionPeticion ctx,
        ISolicitudPermisoRepositorio solicitudes, IPersonaRepositorio personas, ITipoPermisoRepositorio tipos,
        IServicioAprobacionJerarquica aprobacion, CancellationToken ct, IVerificadorStepUp? stepUp = null)
    {
        if (await ActorAutenticado(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } s) return Results.NotFound();
        // Contrato del motor compartido: la existencia de la persona se verifica aqui, ANTES de EsElegibleAsync.
        if (await personas.ObtenerAsync(inst, s.PersonaId, ct) is not { } persona) return Results.NotFound();
        if (!await aprobacion.EsElegibleAsync(actor, inst, persona, "permisos", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (aprobar && actor.PersonaId is { } pid && pid == s.PersonaId)
            return Results.Conflict(new { error = "Separaci\u00f3n de deberes: no se puede aprobar la propia solicitud de permiso." });
        if (s.Estado != EstadoSolicitudPermiso.Solicitada)
            return Results.Conflict(new { error = $"Transici\u00f3n no permitida desde el estado {s.Estado}." });
        if (aprobar && stepUp is not null && await stepUp.VerificarAsync(http, actor, inst, "permiso", id, ct) is { } errStepUp) return errStepUp;

        string? m = null;
        if (!aprobar)
        {
            m = motivo?.Trim();
            if (string.IsNullOrEmpty(m) || m.Length > 1000) return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
        }

        PeriodoNoComputable? periodo = null;
        if (aprobar && await tipos.ObtenerAsync(inst, s.TipoPermisoId, ct) is { AfectaAntiguedad: true }
            && s.FechaDesde is { } desde && s.FechaHasta is { } hasta)
        {
            periodo = new PeriodoNoComputable
            {
                InstitucionId = inst, PersonaId = s.PersonaId, Tipo = TipoPeriodoNoComputable.LicenciaSinGoce,
                Desde = desde, Hasta = hasta, FechaCreacion = DateTimeOffset.UtcNow,
            };
        }

        s.Estado = aprobar ? EstadoSolicitudPermiso.Aprobada : EstadoSolicitudPermiso.Rechazada;
        s.ResueltoPor = actor.Id;
        s.FechaResolucion = DateTimeOffset.UtcNow;
        if (!aprobar) s.MotivoResolucion = m;
        await solicitudes.ResolverAsync(s, aprobar ? "permiso_solicitud_aprobada" : "permiso_solicitud_rechazada", actor.Id,
            periodo, eliminarPeriodoLigado: !aprobar, ct);
        if (aprobar) await OrganigramaEndpoints.RegistrarSnapshotAsync(http, inst, actor.Id, EntidadTipoSnapshot.Permisos, s.Id, s.PersonaId, ct);
        return Results.Ok(Dto(s));
    }

    /// <summary>Actor autenticado de una institucion (null = 403). La elegibilidad concreta se evalua despues, por solicitud.</summary>
    private static async Task<Usuario?> ActorAutenticado(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null } && actor.InstitucionId == ctx.InstitucionId ? actor : null;
    }

    private static async Task<Usuario?> ActorConPermiso(HttpContext http, ContextoInstitucionPeticion ctx, string recurso, string accion, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != ctx.InstitucionId) return null;
        return http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, recurso, accion) ? actor : null;
    }

    /// <summary>
    /// Reglas de creacion compartidas por la alta de RH y el autoservicio: tipo activo, campos segun la unidad de medida
    /// (dias habiles u horas), justificacion, sin solape y dentro del tope anual. Devuelve la solicitud persistida o el error HTTP.
    /// </summary>
    internal static async Task<(SolicitudPermiso? Solicitud, IResult? Error)> CrearSolicitudPermisoAsync(long inst, long personaId,
        long solicitadoPor, SolicitudPermisoAlta a, ITipoPermisoRepositorio tipos, ISolicitudPermisoRepositorio solicitudes,
        ISaldoPermisosServicio saldos, IFeriadoRepositorio feriados, IReloj reloj, CancellationToken ct)
    {
        if (a.TipoPermisoId is not { } tipoId) return (null, Invalido("tipoPermisoId", "El tipo de permiso es obligatorio."));
        // El tipo se valida ANTES de calcular el saldo (CalcularAsync lanza si el tipo no existe).
        if (await tipos.ObtenerAsync(inst, tipoId, ct) is not { Activo: true } tipo)
            return (null, Results.Conflict(new { error = "El tipo de permiso no existe o est\u00e1 inactivo." }));

        var justificacion = a.Justificacion?.Trim();
        if (justificacion is { Length: > 1000 }) return (null, Invalido("justificacion", "La justificaci\u00f3n no puede exceder 1000 caracteres."));
        if (tipo.RequiereJustificacion && string.IsNullOrEmpty(justificacion))
            return (null, Invalido("justificacion", "El tipo de permiso requiere justificaci\u00f3n."));

        var s = new SolicitudPermiso
        {
            InstitucionId = inst, PersonaId = personaId, TipoPermisoId = tipoId,
            Justificacion = string.IsNullOrEmpty(justificacion) ? null : justificacion,
            Estado = EstadoSolicitudPermiso.Solicitada, SolicitadoPor = solicitadoPor, FechaCreacion = DateTimeOffset.UtcNow,
        };
        DateOnly desde, hasta;
        TimeOnly? hIni = null, hFin = null;

        if (tipo.UnidadMedida == UnidadMedidaPermiso.Dias)
        {
            if (a.FechaDesde is not { } d) return (null, Invalido("fechaDesde", "La fecha de inicio es obligatoria."));
            if (a.FechaHasta is not { } h) return (null, Invalido("fechaHasta", "La fecha de fin es obligatoria."));
            if (h < d) return (null, Invalido("fechaHasta", "La fecha de fin no puede ser anterior a la de inicio."));
            if (h.DayNumber - d.DayNumber >= VacacionesEndpoints.MaxDiasPeriodo)
                return (null, Invalido("fechaHasta", "El per\u00edodo no puede exceder un a\u00f1o."));
            var dias = CalendarioHabil.DiasHabiles(d, h, await feriados.FechasActivasAsync(inst, d.Year, h.Year, ct));
            if (dias == 0) return (null, Invalido("fechaDesde", "El per\u00edodo no tiene d\u00edas h\u00e1biles."));
            desde = d; hasta = h;
            s.FechaDesde = d; s.FechaHasta = h; s.Cantidad = dias;
        }
        else
        {
            if (a.Fecha is not { } f) return (null, Invalido("fecha", "La fecha es obligatoria."));
            if (a.HoraInicio is not { } hi) return (null, Invalido("horaInicio", "La hora de inicio es obligatoria."));
            if (a.HoraFin is not { } hf) return (null, Invalido("horaFin", "La hora de fin es obligatoria."));
            if (hf <= hi) return (null, Invalido("horaFin", "La hora de fin debe ser posterior a la de inicio."));
            desde = f; hasta = f; hIni = hi; hFin = hf;
            s.Fecha = f; s.HoraInicio = hi; s.HoraFin = hf; s.Cantidad = CalculoPermiso.HorasEntre(hi, hf);
        }

        if (await solicitudes.SolapaAsync(inst, personaId, desde, hasta, hIni, hFin, null, ct))
            return (null, Results.Conflict(new { error = "Ya existe una solicitud de permiso que se traslapa con ese per\u00edodo." }));

        if (tipo.TopeAnual is not null)
        {
            var saldo = await saldos.CalcularAsync(inst, personaId, tipoId, desde.Year, ct);
            if (saldo.TieneTope && saldo.Disponible - s.Cantidad < 0)
                return (null, Results.Conflict(new { error = "La solicitud excede el saldo disponible del tipo de permiso." }));
        }

        await solicitudes.CrearAsync(s, solicitadoPor, ct);
        return (s, null);
    }

    internal static SolicitudPermisoDto Dto(SolicitudPermiso s) => new(s.Id, s.PersonaId, s.TipoPermisoId, s.FechaDesde, s.FechaHasta,
        s.Fecha, s.HoraInicio, s.HoraFin, s.Cantidad, s.Justificacion, s.Estado.ToString(), s.SolicitadoPor, s.ResueltoPor,
        s.FechaResolucion, s.MotivoResolucion, s.FechaCreacion);

    internal static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
