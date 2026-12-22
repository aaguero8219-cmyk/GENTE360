using Gente360.Dominio.Organigrama;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Solicitudes de vacaciones: saldo, alta (RH/jefatura), bandeja y resolucion jerarquica.
/// Aprobar/rechazar: aprobador designado de la unidad de la persona o de uno de sus ancestros (NO gateado por poblacion),
/// o respaldo central (vacaciones.aprobar + alcance de poblacion). Separacion de deberes: nadie aprueba su propia solicitud.
/// </summary>
public static class VacacionesEndpoints
{
    public const int MaxDiasPeriodo = 366;
    /// <summary>Horizonte maximo de proyeccion de saldo (anios desde hoy): evita materializar periodos futuros arbitrarios.</summary>
    public const int HorizonteAnios = 2;

    /// <summary>Un dia de la boleta: Fraccion 1.0 (completo) o 0.5 (medio dia).</summary>
    public sealed record DiaAlta(DateOnly Fecha, decimal Fraccion);
    /// <summary>Boleta de uno o varios tramos: la lista de dias marcados (solo habiles).</summary>
    public sealed record SolicitudAlta(IReadOnlyList<DiaAlta>? Dias);
    /// <summary>Boleta hija: los dias (de la madre) que se trabajaron y se devuelven al saldo. Fraccion 1.0 o 0.5 por dia.</summary>
    public sealed record ReintegroAlta(IReadOnlyList<DiaAlta>? Dias);
    public sealed record MotivoRechazo(string? Motivo);

    public sealed record SolicitudDto(
        long Id, long PersonaId, DateOnly FechaDesde, DateOnly FechaHasta, decimal DiasHabiles, string Estado, string? Observacion,
        long SolicitadoPor, long? AprobadoPor, DateTimeOffset? FechaResolucion, DateTimeOffset FechaCreacion,
        IReadOnlyList<DiaAlta> Dias, string Tipo = "Madre", long? BoletaMadreId = null);

    /// <summary>Item de bandeja: incluye el tipo (Madre/Hija), la madre a la que pertenece una hija y los dias de la boleta.</summary>
    public sealed record ItemBandejaDto(long Id, long PersonaId, string PersonaNombre, long? UnidadId, DateOnly FechaDesde, DateOnly FechaHasta,
        decimal DiasHabiles, DateTimeOffset FechaCreacion, string Tipo, long? BoletaMadreId, IReadOnlyList<DiaAlta> Dias);

    /// <summary>
    /// Saldo por periodos. TotalDisponible YA descuenta las boletas pendientes y aprobadas (su consumo se registra al crearlas).
    /// Reservado = solo dias de solicitudes anteriores al libro de periodos (sin movimientos), que aun no estan descontadas.
    /// </summary>
    public sealed record SaldoDto(IReadOnlyList<SaldoPeriodo> Periodos, decimal TotalDisponible, decimal Reservado, bool TienePrograma, IReadOnlyList<SolicitudDto> Solicitudes);

    public static void MapVacaciones(this IEndpointRouteBuilder app)
    {
        app.MapGet("/personas/{id:long}/vacaciones/saldo", async (long id, DateOnly? fecha, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, ISaldoVacacionesServicio saldos,
            ISolicitudVacacionesRepositorio solicitudes, IReloj reloj, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, "expediente", "ver", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            var hoy = reloj.HoyCR();
            var tope = hoy.AddYears(HorizonteAnios);
            var s = await saldos.CalcularAsync(inst, id, fecha is { } fx ? (fx > tope ? tope : fx) : hoy, ct);
            var lista = await ListaDtoAsync(solicitudes, inst, id, ct);
            return Results.Ok(new SaldoDto(s.Periodos, s.TotalDisponible, await solicitudes.ReservadoAsync(inst, id, ct), s.TienePrograma, lista));
        }).RequireAuthorization();

        app.MapPost("/personas/{id:long}/vacaciones", async (long id, SolicitudAlta a, HttpContext http, ContextoInstitucionPeticion ctx,
            IPersonaRepositorio personas, IAlcancePoblacion alcance, ISaldoVacacionesServicio saldos,
            ISolicitudVacacionesRepositorio solicitudes, IFeriadoRepositorio feriados, IReloj reloj, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, "expediente", "editar", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();

            var (s, error) = await CrearSolicitudAsync(inst, id, a, actor.Id, saldos, solicitudes, feriados, reloj, ct);
            if (error is not null) return error;
            return Results.Created($"/personas/{id}/vacaciones/saldo", await DtoConDiasAsync(solicitudes, inst, s!, ct));
        }).RequireAuthorization();

        app.MapPost("/personas/{id:long}/vacaciones/{madreId:long}/reintegro", async (long id, long madreId, ReintegroAlta a, HttpContext http,
            ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, IAlcancePoblacion alcance, ISolicitudVacacionesRepositorio solicitudes, CancellationToken ct) =>
        {
            if (await ActorConPermiso(http, ctx, "expediente", "editar", ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await personas.ObtenerAsync(inst, id, ct) is null
                || !await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, alcance, ct)) return Results.NotFound();
            var (s, error) = await CrearReintegroAsync(inst, id, madreId, a, actor.Id, solicitudes, ct);
            if (error is not null) return error;
            return Results.Created($"/personas/{id}/vacaciones/saldo", await DtoConDiasAsync(solicitudes, inst, s!, ct));
        }).RequireAuthorization();

        app.MapGet("/vacaciones/bandeja", async (int? pagina, int? tamano, HttpContext http, ContextoInstitucionPeticion ctx,
            IAlcancePoblacion alcance, ISolicitudVacacionesRepositorio solicitudes, IServicioAprobacionJerarquica aprobacion, CancellationToken ct) =>
        {
            if (await ActorVacaciones(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            var designadas = await aprobacion.UnidadesAprobablesAsync(actor, inst, ct);
            var central = http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "vacaciones", "aprobar")
                ? await alcance.ResolverAsync(actor, inst, ct) : null;
            if (designadas.Count == 0 && central is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var (items, total) = await solicitudes.BandejaAsync(inst, designadas, central,
                Math.Max(pagina ?? 1, 1), Math.Clamp(tamano ?? 20, 1, 100), ct);
            var diasPor = await solicitudes.DiasDeVariasAsync(inst, items.Select(i => i.Id).ToList(), ct);
            var dtos = items.Select(i => new ItemBandejaDto(i.Id, i.PersonaId, i.PersonaNombre, i.UnidadId, i.FechaDesde, i.FechaHasta,
                i.DiasHabiles, i.FechaCreacion, i.Tipo.ToString(), i.BoletaMadreId,
                DiasDto(diasPor.TryGetValue(i.Id, out var ds) ? ds : null))).ToList();
            return Results.Ok(new { items = dtos, total });
        }).RequireAuthorization();

        app.MapPost("/vacaciones/{id:long}/aprobar", (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudVacacionesRepositorio solicitudes, IPersonaRepositorio personas, IServicioAprobacionJerarquica aprobacion, IVerificadorStepUp stepUp, CancellationToken ct) =>
            Resolver(id, "vacaciones_solicitud_aprobada", conSeparacion: true, null, http, ctx, solicitudes, personas, aprobacion, ct,
                (s, actor, _) => { s.Estado = EstadoSolicitud.Aprobada; s.AprobadoPor = actor.Id; }, revertir: false, stepUp: stepUp))
            .RequireAuthorization();

        app.MapPost("/vacaciones/{id:long}/rechazar", (long id, MotivoRechazo? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudVacacionesRepositorio solicitudes, IPersonaRepositorio personas, IServicioAprobacionJerarquica aprobacion, CancellationToken ct) =>
            Resolver(id, "vacaciones_solicitud_rechazada", conSeparacion: false, cuerpo?.Motivo, http, ctx, solicitudes, personas, aprobacion, ct,
                (s, _, motivo) => { s.Estado = EstadoSolicitud.Rechazada; s.Observacion = motivo; }, revertir: true, motivoObligatorio: true))
            .RequireAuthorization();

        app.MapPost("/vacaciones/{id:long}/cancelar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudVacacionesRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct) =>
        {
            if (await ActorVacaciones(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } s) return Results.NotFound();
            var propia = s.SolicitadoPor == actor.Id;
            if (!propia)
            {
                // RH/jefatura: expediente.editar con alcance sobre la persona (fuera de alcance no revela existencia: 404).
                if (!http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "expediente", "editar"))
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, s.PersonaId, personas, alcance, ct)) return Results.NotFound();
            }
            if (s.ProcesoColectivoId is not null)
                return Results.Conflict(new { error = "Las boletas de un proceso colectivo se resuelven desde el proceso." });
            if (s.Estado != EstadoSolicitud.Solicitada)
                return Results.Conflict(new { error = $"Solo se puede cancelar una solicitud en estado Solicitada (estado actual: {s.Estado})." });
            s.Estado = EstadoSolicitud.Cancelada;
            s.FechaResolucion = DateTimeOffset.UtcNow;
            await solicitudes.AnularMovimientosAsync(inst, s.Id, "vacaciones_solicitud_cancelada", actor.Id, ct);
            return Results.Ok(await DtoConDiasAsync(solicitudes, inst, s, ct));
        }).RequireAuthorization();
    }

    // NOTA de concurrencia: validar el estado y guardar no es atomico; dos resoluciones simultaneas de la misma solicitud
    // podrian pasar ambas la verificacion y gana la ultima escritura (misma brecha aceptada que en la verificacion de atestados).
    private static async Task<IResult> Resolver(long id, string accion, bool conSeparacion, string? motivo, HttpContext http,
        ContextoInstitucionPeticion ctx, ISolicitudVacacionesRepositorio solicitudes, IPersonaRepositorio personas,
        IServicioAprobacionJerarquica aprobacion, CancellationToken ct, Action<SolicitudVacaciones, Usuario, string?> mutar, bool revertir, bool motivoObligatorio = false, IVerificadorStepUp? stepUp = null)
    {
        if (await ActorVacaciones(http, ctx, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } s) return Results.NotFound();
        if (s.ProcesoColectivoId is not null)
            return Results.Conflict(new { error = "La boleta pertenece a un proceso colectivo de la UTH: se aprueba o rechaza desde el proceso." });
        if (await personas.ObtenerAsync(inst, s.PersonaId, ct) is not { } persona) return Results.NotFound();
        if (!await aprobacion.EsElegibleAsync(actor, inst, persona, "vacaciones", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (conSeparacion && actor.PersonaId is { } pid && pid == s.PersonaId)
            return Results.Conflict(new { error = "Separaci\u00f3n de deberes: no se puede aprobar la propia solicitud de vacaciones." });
        if (s.Estado != EstadoSolicitud.Solicitada)
            return Results.Conflict(new { error = $"Transici\u00f3n no permitida desde el estado {s.Estado}." });
        if (stepUp is not null && await stepUp.VerificarAsync(http, actor, inst, "vacaciones", id, ct) is { } errStepUp) return errStepUp;
        string? m = null;
        if (motivoObligatorio)
        {
            m = motivo?.Trim();
            if (string.IsNullOrEmpty(m) || m.Length > 1000) return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
        }
        mutar(s, actor, m);
        s.FechaResolucion = DateTimeOffset.UtcNow;
        // Aprobar una boleta hija escribe los Reintegro (unico momento en que mueve saldo); rechazarla no reintegra nada.
        // Rechazar una madre revierte el consumo (anula los movimientos); en una hija no hay movimientos que anular.
        // En todos los casos el estado se persiste en la misma transaccion. La solicitud viene del repo en este mismo scope (tracked).
        if (!revertir && s.Tipo == TipoBoleta.Hija) await solicitudes.AprobarReintegroAsync(s, accion, actor.Id, ct);
        else if (revertir) await solicitudes.AnularMovimientosAsync(inst, s.Id, accion, actor.Id, ct);
        else await solicitudes.ActualizarEstadoAsync(s, accion, actor.Id, ct);
        if (!revertir && s.Tipo != TipoBoleta.Hija) await OrganigramaEndpoints.RegistrarSnapshotAsync(http, inst, actor.Id, EntidadTipoSnapshot.Vacaciones, s.Id, s.PersonaId, ct);
        return Results.Ok(await DtoConDiasAsync(solicitudes, inst, s, ct));
    }

    /// <summary>Actor autenticado de una institucion (null = 403). La elegibilidad concreta se evalua despues, por solicitud.</summary>
    internal static async Task<Usuario?> ActorVacaciones(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is null) return null;
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null } && actor.InstitucionId == ctx.InstitucionId ? actor : null;
    }

    internal static async Task<Usuario?> ActorConPermiso(HttpContext http, ContextoInstitucionPeticion ctx, string recurso, string accion, CancellationToken ct)
    {
        var actor = await ActorVacaciones(http, ctx, ct);
        return actor is not null && http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, recurso, accion) ? actor : null;
    }

    /// <summary>
    /// Reglas de creacion de una boleta, compartidas por la alta de RH/jefatura y el autoservicio /me/vacaciones:
    /// dias no vacios, unicos, habiles (sin fin de semana ni feriado), fraccion 0.5 o 1.0; sin solape a nivel de dia;
    /// con programa; y dentro del saldo PROYECTADO a la fecha del primer dia (FIFO sin negativo).
    /// Persiste, en una transaccion, la boleta + sus dias + los movimientos de consumo (se descuentan al CREAR, no al aprobar;
    /// rechazar/cancelar los anula). Devuelve la solicitud persistida o el resultado HTTP de error (400/409).
    /// </summary>
    internal static async Task<(SolicitudVacaciones? Solicitud, IResult? Error)> CrearSolicitudAsync(long inst, long personaId,
        SolicitudAlta a, long solicitadoPor, ISaldoVacacionesServicio saldos, ISolicitudVacacionesRepositorio solicitudes,
        IFeriadoRepositorio feriados, IReloj reloj, CancellationToken ct)
    {
        if (a.Dias is not { Count: > 0 } marcados) return (null, Invalido("dias", "Marque al menos un d\u00eda."));
        if (marcados.Count > MaxDiasPeriodo) return (null, Invalido("dias", "La boleta no puede exceder un a\u00f1o."));
        if (marcados.Any(d => d.Fraccion != 1m && d.Fraccion != 0.5m)) return (null, Invalido("dias", "Cada d\u00eda debe ser completo (1) o medio d\u00eda (0.5)."));
        if (marcados.Select(d => d.Fecha).Distinct().Count() != marcados.Count) return (null, Invalido("dias", "Hay fechas repetidas."));

        var ordenados = marcados.OrderBy(d => d.Fecha).ToList();
        var desde = ordenados[0].Fecha;
        var hasta = ordenados[^1].Fecha;
        if (desde > reloj.HoyCR().AddYears(HorizonteAnios)) return (null, Invalido("dias", $"La fecha de inicio no puede superar {HorizonteAnios} a\u00f1os desde hoy."));
        var festivos = await feriados.FechasActivasAsync(inst, desde.Year, hasta.Year, ct);
        if (ordenados.Any(d => CalendarioHabil.DiasHabiles(d.Fecha, d.Fecha, festivos) == 0))
            return (null, Invalido("dias", "Solo se pueden marcar d\u00edas h\u00e1biles (sin fines de semana ni feriados)."));

        if (await solicitudes.SolapaDiasAsync(inst, personaId, ordenados.Select(d => d.Fecha).ToList(), ct))
            return (null, Results.Conflict(new { error = "Ya existe una solicitud de vacaciones que se traslapa con esos d\u00edas." }));

        var total = ordenados.Sum(d => d.Fraccion);
        var saldo = await saldos.CalcularAsync(inst, personaId, desde, ct); // saldo proyectado a la fecha de inicio
        if (!saldo.TienePrograma) return (null, Results.Conflict(new { error = "La persona no tiene programa de vacaciones asignado." }));
        var pendientesAntiguos = await solicitudes.ReservadoAsync(inst, personaId, ct); // solo solicitudes sin movimientos
        var fifo = AsignadorFifo.Asignar(
            saldo.Periodos.Select(p => new SaldoPeriodoFifo(p.PeriodoId, p.Disponible, !p.Cerrado)).ToList(),
            ordenados.Select(d => (d.Fecha, d.Fraccion)).ToList(), permitirNegativo: false);
        if (fifo.Faltante > 0m || total > saldo.TotalDisponible - pendientesAntiguos)
            return (null, Results.Conflict(new { error = "La solicitud excede el saldo disponible." }));

        var ahora = DateTimeOffset.UtcNow;
        var s = new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = personaId, FechaDesde = desde, FechaHasta = hasta, DiasHabiles = total,
            Tipo = TipoBoleta.Madre, Estado = EstadoSolicitud.Solicitada, SolicitadoPor = solicitadoPor, FechaCreacion = ahora,
        };
        var filas = fifo.Asignaciones
            .Select(x => new DiaVacaciones { InstitucionId = inst, Fecha = x.Fecha, Fraccion = x.Fraccion, PeriodoId = x.PeriodoId }).ToList();
        var movimientos = fifo.Asignaciones.GroupBy(x => x.PeriodoId)
            .Select(g => new MovimientoVacaciones
            {
                InstitucionId = inst, PeriodoId = g.Key, Tipo = TipoMovimiento.Consumo, Dias = g.Sum(x => x.Fraccion),
                Fecha = ahora, CreadoPor = solicitadoPor,
            }).ToList();
        await solicitudes.CrearConDiasAsync(s, filas, movimientos, solicitadoPor, ct);
        return (s, null);
    }

    /// <summary>
    /// Alta de una boleta hija de reintegro (dias trabajados que estaban tomados como vacaciones en una madre APROBADA de la misma persona).
    /// Reglas: madre existente de la persona (404) y aprobada (409); dias unicos, 0.5/1.0, y presentes en la madre (400);
    /// lo pedido + lo ya reintegrado/pendiente del dia no supera lo que la madre consumio ese dia (409). Retroactivo permitido.
    /// La hija queda Solicitada SIN movimientos: guarda, por dia, la fraccion repartida entre los periodos de donde salio el dia
    /// (proporcional a como la madre lo consumio); los Reintegro se escriben solo al aprobarla (repo.AprobarReintegroAsync).
    /// </summary>
    internal static async Task<(SolicitudVacaciones? Solicitud, IResult? Error)> CrearReintegroAsync(long inst, long personaId, long madreId,
        ReintegroAlta a, long solicitadoPor, ISolicitudVacacionesRepositorio solicitudes, CancellationToken ct)
    {
        if (await solicitudes.ObtenerAsync(inst, madreId, ct) is not { } madre || madre.PersonaId != personaId) return (null, Results.NotFound());
        if (madre.Tipo != TipoBoleta.Madre) return (null, Results.Conflict(new { error = "Solo se puede reintegrar sobre una boleta madre." }));
        if (madre.Estado != EstadoSolicitud.Aprobada)
            return (null, Results.Conflict(new { error = $"Solo se puede reintegrar sobre una boleta aprobada (estado actual: {madre.Estado})." }));
        if (a.Dias is not { Count: > 0 } pedidos) return (null, Invalido("dias", "Marque al menos un d\u00eda."));
        if (pedidos.Any(d => d.Fraccion != 1m && d.Fraccion != 0.5m)) return (null, Invalido("dias", "Cada d\u00eda debe ser completo (1) o medio d\u00eda (0.5)."));
        if (pedidos.Select(d => d.Fecha).Distinct().Count() != pedidos.Count) return (null, Invalido("dias", "Hay fechas repetidas."));

        var filasMadre = (await solicitudes.DiasDeAsync(inst, madreId, ct)).ToLookup(d => d.Fecha);
        if (pedidos.Any(d => !filasMadre.Contains(d.Fecha))) return (null, Invalido("dias", "Solo se pueden reintegrar d\u00edas que estaban en la boleta de vacaciones."));

        var ordenados = pedidos.OrderBy(d => d.Fecha).ToList();
        var filas = new List<DiaVacaciones>();
        foreach (var d in ordenados)
        {
            var origen = filasMadre[d.Fecha].OrderBy(x => x.Id).ToList();
            var consumido = origen.Sum(x => x.Fraccion);
            var ya = await solicitudes.ReintegradoPorDiaAsync(inst, madreId, d.Fecha, ct);
            if (d.Fraccion + ya > consumido)
                return (null, Results.Conflict(new { error = $"El d\u00eda {d.Fecha:yyyy-MM-dd} ya tiene reintegrado o pendiente {ya} de {consumido} d\u00edas consumidos." }));
            // Reparto proporcional entre los periodos de donde salio el dia; la ultima fila absorbe el redondeo.
            var restante = d.Fraccion;
            for (var i = 0; i < origen.Count; i++)
            {
                var parte = i == origen.Count - 1 ? restante : Math.Round(d.Fraccion * origen[i].Fraccion / consumido, 2);
                restante -= parte;
                if (parte > 0m) filas.Add(new DiaVacaciones { InstitucionId = inst, Fecha = d.Fecha, Fraccion = parte, PeriodoId = origen[i].PeriodoId });
            }
        }

        var s = new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = personaId, FechaDesde = ordenados[0].Fecha, FechaHasta = ordenados[^1].Fecha,
            DiasHabiles = ordenados.Sum(d => d.Fraccion), Tipo = TipoBoleta.Hija, BoletaMadreId = madreId,
            Estado = EstadoSolicitud.Solicitada, SolicitadoPor = solicitadoPor, FechaCreacion = DateTimeOffset.UtcNow,
        };
        await solicitudes.CrearConDiasAsync(s, filas, [], solicitadoPor, ct);
        return (s, null);
    }

    internal static SolicitudDto Dto(SolicitudVacaciones s, IReadOnlyList<DiaVacaciones>? dias = null) => new(s.Id, s.PersonaId, s.FechaDesde, s.FechaHasta, s.DiasHabiles,
        s.Estado.ToString(), s.Observacion, s.SolicitadoPor, s.AprobadoPor, s.FechaResolucion, s.FechaCreacion, DiasDto(dias), s.Tipo.ToString(), s.BoletaMadreId);

    /// <summary>Un dia partido entre dos periodos (dos filas) se muestra como un solo dia con la fraccion total.</summary>
    private static IReadOnlyList<DiaAlta> DiasDto(IReadOnlyList<DiaVacaciones>? dias) =>
        dias is null ? [] : dias.GroupBy(d => d.Fecha).OrderBy(g => g.Key).Select(g => new DiaAlta(g.Key, g.Sum(x => x.Fraccion))).ToList();

    internal static async Task<SolicitudDto> DtoConDiasAsync(ISolicitudVacacionesRepositorio solicitudes, long inst, SolicitudVacaciones s, CancellationToken ct) =>
        Dto(s, await solicitudes.DiasDeAsync(inst, s.Id, ct));

    internal static async Task<List<SolicitudDto>> ListaDtoAsync(ISolicitudVacacionesRepositorio solicitudes, long inst, long personaId, CancellationToken ct)
    {
        var lista = await solicitudes.ListarPorPersonaAsync(inst, personaId, ct);
        var dias = await solicitudes.DiasDeVariasAsync(inst, lista.Select(x => x.Id).ToList(), ct);
        return lista.Select(x => Dto(x, dias.GetValueOrDefault(x.Id))).ToList();
    }

    internal static IResult Invalido(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
