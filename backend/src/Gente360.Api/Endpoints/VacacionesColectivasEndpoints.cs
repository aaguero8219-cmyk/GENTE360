using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Proceso colectivo de vacaciones de la UTH: Talento Humano elige funcionarios activos y UNA misma agenda de fechas (uno o varios tramos);
/// <c>solicitar</c> genera una boleta Madre por funcionario (FIFO, con saldo negativo PERMITIDO contra el periodo en curso, unico caso donde
/// se admite) y la jefa de la UTH aprueba o rechaza TODAS en bloque. Separacion de deberes: ni quien genera ni quien aprueba pueden estar
/// entre los funcionarios del proceso; ademas el aprobador no puede ser el generador. Las boletas colectivas se resuelven SOLO desde el proceso
/// (no por la bandeja jerarquica individual).
/// </summary>
public static class VacacionesColectivasEndpoints
{
    public const string Recurso = "vacaciones";
    public const string AccionGenerar = "colectiva.generar";
    public const string AccionAprobar = "colectiva.aprobar";
    public const int MaxTramos = 31;
    public const int MaxFuncionarios = 5000;

    public sealed record TramoAlta(DateOnly FechaDesde, DateOnly FechaHasta);
    public sealed record ColectivaAlta(string? Nombre, IReadOnlyList<TramoAlta>? Tramos, IReadOnlyList<long>? PersonaIds);
    public sealed record MotivoColectiva(string? Motivo);
    public sealed record Excluido(long PersonaId, string Motivo);
    public sealed record BoletaColectivaDto(long Id, long PersonaId, string PersonaNombre, DateOnly FechaDesde, DateOnly FechaHasta, decimal DiasHabiles, string Estado);
    public sealed record ResultadoSolicitud(string Estado, IReadOnlyList<BoletaColectivaDto> Generadas, IReadOnlyList<Excluido> Excluidos);
    public sealed record ColectivaDto(
        long Id, string Nombre, string Estado, long GeneradoPor, DateTimeOffset FechaCreacion, long? AprobadoPor, DateTimeOffset? FechaResolucion,
        string? Observacion, IReadOnlyList<TramoAlta> Tramos, IReadOnlyList<long> PersonaIds,
        IReadOnlyList<BoletaColectivaDto> Boletas, IReadOnlyList<Excluido> Excluidos);

    public static void MapVacacionesColectivas(this IEndpointRouteBuilder app)
    {
        app.MapPost("/vacaciones/colectivas", async (ColectivaAlta a, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IAlcancePoblacion alcance, IProcesoColectivoRepositorio procesos, ISolicitudVacacionesRepositorio solicitudes, IReloj reloj, CancellationToken ct) =>
        {
            if (await VacacionesEndpoints.ActorConPermiso(http, ctx, Recurso, AccionGenerar, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;

            var nombre = a.Nombre?.Trim();
            if (string.IsNullOrEmpty(nombre) || nombre.Length > 200) return VacacionesEndpoints.Invalido("nombre", "El nombre es obligatorio (m\u00e1ximo 200 caracteres).");
            if (ValidarTramos(a.Tramos, reloj.HoyCR()) is { } errTramos) return errTramos;
            var ids = (a.PersonaIds ?? []).Distinct().ToList();
            if (ids.Count == 0 || ids.Count > MaxFuncionarios) return VacacionesEndpoints.Invalido("personaIds", $"Seleccione de 1 a {MaxFuncionarios} funcionarios.");

            // SoD: quien genera no puede ser uno de los funcionarios del proceso.
            if (actor.PersonaId is { } pid && ids.Contains(pid))
                return Results.Conflict(new { error = "Separaci\u00f3n de deberes: quien genera el proceso colectivo no puede estar entre los funcionarios incluidos." });

            var visible = await alcance.ResolverAsync(actor, inst, ct);
            foreach (var id in ids)
                if (await personas.ObtenerAsync(inst, id, ct) is not { } p || !visible.Permite(p.UnidadId))
                    return VacacionesEndpoints.Invalido("personaIds", "Hay funcionarios inexistentes o fuera de su alcance.");

            var proceso = new ProcesoColectivoVacaciones
            {
                InstitucionId = inst, Nombre = nombre, Estado = EstadoProcesoColectivo.Borrador, GeneradoPor = actor.Id, FechaCreacion = DateTimeOffset.UtcNow,
                Tramos = a.Tramos!.OrderBy(t => t.FechaDesde).Select(t => new TramoProcesoColectivo { InstitucionId = inst, FechaDesde = t.FechaDesde, FechaHasta = t.FechaHasta }).ToList(),
            };
            await procesos.CrearAsync(proceso, ids, actor.Id, ct);
            var dto = await DtoAsync(proceso, inst, procesos, personas, ct);
            return Results.Created($"/vacaciones/colectivas/{proceso.Id}", dto);
        }).RequireAuthorization();

        app.MapPost("/vacaciones/colectivas/{id:long}/solicitar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IAlcancePoblacion alcance, IProcesoColectivoRepositorio procesos, ISolicitudVacacionesRepositorio solicitudes, ISaldoVacacionesServicio saldos,
            IFeriadoRepositorio feriados, IReloj reloj, CancellationToken ct) =>
        {
            if (await VacacionesEndpoints.ActorConPermiso(http, ctx, Recurso, AccionGenerar, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            if (await procesos.ObtenerAsync(inst, id, ct) is not { } proceso) return Results.NotFound();
            if (proceso.GeneradoPor != actor.Id) return Results.StatusCode(StatusCodes.Status403Forbidden); // solo el generador
            if (proceso.Estado != EstadoProcesoColectivo.Borrador)
                return Results.Conflict(new { error = $"Solo se puede solicitar un proceso en Borrador (estado actual: {proceso.Estado})." });
            // SoD re-validada: la seleccion pudo cambiar de manos o el actor ligarse a una persona despues de generar.
            if (actor.PersonaId is { } pid && proceso.Participantes.Any(p => p.PersonaId == pid))
                return Results.Conflict(new { error = "Separaci\u00f3n de deberes: quien genera el proceso colectivo no puede estar entre los funcionarios incluidos." });
            if (!await procesos.ReclamarSolicitadoAsync(inst, id, ct))
                return Results.Conflict(new { error = "El proceso ya fue solicitado." });

            try
            {
                var visible = await alcance.ResolverAsync(actor, inst, ct);
                var fechas = await DiasHabilesAsync(proceso, feriados, inst, ct);
                var existentes = (await procesos.BoletasAsync(inst, id, ct)).ToDictionary(b => b.PersonaId);
                var excluidos = new List<Excluido>();
                var generadas = new List<SolicitudVacaciones>();

                foreach (var part in proceso.Participantes.OrderBy(p => p.PersonaId))
                {
                    part.MotivoExclusion = null;
                    if (existentes.TryGetValue(part.PersonaId, out var previa)) { generadas.Add(previa); continue; } // reintento tras un fallo parcial
                    var (boleta, motivo) = await GenerarBoletaAsync(inst, part.PersonaId, id, fechas, actor, visible, personas, saldos, solicitudes, reloj, ct);
                    if (boleta is not null) generadas.Add(boleta);
                    else { part.MotivoExclusion = motivo; excluidos.Add(new Excluido(part.PersonaId, motivo!)); }
                }

                await procesos.GuardarSolicitudAsync(proceso, generadas.Count, excluidos.Count, actor.Id, ct);
                if (generadas.Count == 0) await procesos.LiberarBorradorAsync(inst, id, ct); // nada que aprobar: sigue editable/reintentable
                var cache = new Dictionary<long, string>();
                return Results.Ok(new ResultadoSolicitud(generadas.Count == 0 ? nameof(EstadoProcesoColectivo.Borrador) : nameof(EstadoProcesoColectivo.Solicitado),
                    await BoletasDtoAsync(generadas, inst, personas, cache, ct), excluidos));
            }
            catch
            {
                await procesos.LiberarBorradorAsync(inst, id, CancellationToken.None); // las boletas ya creadas se conservan; un reintento las salta
                throw;
            }
        }).RequireAuthorization();

        app.MapGet("/vacaciones/colectivas", async (HttpContext http, ContextoInstitucionPeticion ctx, IProcesoColectivoRepositorio procesos, CancellationToken ct) =>
        {
            if (await ActorVer(http, ctx, ct) is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var lista = await procesos.ListarAsync(ctx.InstitucionId!.Value, ct);
            return Results.Ok(lista.Select(p => new
            {
                p.Id, p.Nombre, Estado = p.Estado.ToString(), p.GeneradoPor, p.FechaCreacion, p.AprobadoPor, p.FechaResolucion,
                Funcionarios = p.Participantes.Count, Tramos = p.Tramos.OrderBy(t => t.FechaDesde).Select(t => new TramoAlta(t.FechaDesde, t.FechaHasta)),
            }));
        }).RequireAuthorization();

        app.MapGet("/vacaciones/colectivas/{id:long}", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IProcesoColectivoRepositorio procesos,
            IPersonaRepositorio personas, CancellationToken ct) =>
        {
            if (await ActorVer(http, ctx, ct) is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var inst = ctx.InstitucionId!.Value;
            return await procesos.ObtenerAsync(inst, id, ct) is { } p ? Results.Ok(await DtoAsync(p, inst, procesos, personas, ct)) : Results.NotFound();
        }).RequireAuthorization();

        app.MapPost("/vacaciones/colectivas/{id:long}/aprobar", (long id, HttpContext http, ContextoInstitucionPeticion ctx, IProcesoColectivoRepositorio procesos,
            IPersonaRepositorio personas, IVerificadorStepUp stepUp, CancellationToken ct) => Resolver(id, aprobar: true, null, http, ctx, procesos, personas, ct, stepUp)).RequireAuthorization();

        app.MapPost("/vacaciones/colectivas/{id:long}/rechazar", (long id, MotivoColectiva? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            IProcesoColectivoRepositorio procesos, IPersonaRepositorio personas, CancellationToken ct) =>
            Resolver(id, aprobar: false, cuerpo?.Motivo, http, ctx, procesos, personas, ct)).RequireAuthorization();
    }

    private static async Task<IResult> Resolver(long id, bool aprobar, string? motivo, HttpContext http, ContextoInstitucionPeticion ctx,
        IProcesoColectivoRepositorio procesos, IPersonaRepositorio personas, CancellationToken ct, IVerificadorStepUp? stepUp = null)
    {
        if (await VacacionesEndpoints.ActorConPermiso(http, ctx, Recurso, AccionAprobar, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (await procesos.ObtenerAsync(inst, id, ct) is not { } proceso) return Results.NotFound();
        if (proceso.Estado != EstadoProcesoColectivo.Solicitado)
            return Results.Conflict(new { error = $"Transici\u00f3n no permitida desde el estado {proceso.Estado}." });
        var obs = motivo?.Trim();
        if (obs is { Length: > 1000 }) return VacacionesEndpoints.Invalido("motivo", "El motivo no puede exceder 1000 caracteres.");
        if (aprobar)
        {
            if (proceso.GeneradoPor == actor.Id)
                return Results.Conflict(new { error = "Separaci\u00f3n de deberes: quien genera el proceso colectivo no puede aprobarlo." });
            // SoD: la persona ligada al aprobador no puede estar entre los funcionarios del proceso (incluidos o excluidos).
            if (actor.PersonaId is { } pid && proceso.Participantes.Any(p => p.PersonaId == pid))
                return Results.Conflict(new { error = "Separaci\u00f3n de deberes: no se puede aprobar un proceso colectivo que incluye a la persona aprobadora." });
            if (stepUp is not null && await stepUp.VerificarAsync(http, actor, inst, "vacaciones_colectiva", id, ct) is { } errStepUp) return errStepUp;
        }
        if (!await procesos.ResolverEnBloqueAsync(inst, id, aprobar, string.IsNullOrEmpty(obs) ? null : obs, actor.Id, ct))
            return Results.Conflict(new { error = "El proceso ya fue resuelto." });
        var fresco = (await procesos.ObtenerAsync(inst, id, ct))!;
        return Results.Ok(await DtoAsync(fresco, inst, procesos, personas, ct));
    }

    private static async Task<Usuario?> ActorVer(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        var actor = await VacacionesEndpoints.ActorVacaciones(http, ctx, ct);
        if (actor is null) return null;
        var aut = http.RequestServices.GetRequiredService<IAutorizacion>();
        return aut.Puede(actor, Recurso, AccionGenerar) || aut.Puede(actor, Recurso, AccionAprobar) ? actor : null;
    }

    private static IResult? ValidarTramos(IReadOnlyList<TramoAlta>? tramos, DateOnly hoy)
    {
        if (tramos is not { Count: > 0 } || tramos.Count > MaxTramos) return VacacionesEndpoints.Invalido("tramos", $"Indique de 1 a {MaxTramos} tramos de fechas.");
        var tope = hoy.AddYears(VacacionesEndpoints.HorizonteAnios);
        foreach (var t in tramos)
        {
            if (t.FechaHasta < t.FechaDesde) return VacacionesEndpoints.Invalido("tramos", "En cada tramo la fecha final no puede ser anterior a la inicial.");
            if (t.FechaHasta.DayNumber - t.FechaDesde.DayNumber >= VacacionesEndpoints.MaxDiasPeriodo) return VacacionesEndpoints.Invalido("tramos", "Un tramo no puede exceder un a\u00f1o.");
            if (t.FechaDesde > tope) return VacacionesEndpoints.Invalido("tramos", $"La fecha de inicio no puede superar {VacacionesEndpoints.HorizonteAnios} a\u00f1os desde hoy.");
        }
        var orden = tramos.OrderBy(t => t.FechaDesde).ToList();
        for (var i = 1; i < orden.Count; i++)
            if (orden[i].FechaDesde <= orden[i - 1].FechaHasta) return VacacionesEndpoints.Invalido("tramos", "Los tramos no pueden traslaparse entre s\u00ed.");
        return null;
    }

    /// <summary>Dias lunes a viernes no feriados de todos los tramos, unicos y en orden de fecha.</summary>
    private static async Task<IReadOnlyList<DateOnly>> DiasHabilesAsync(ProcesoColectivoVacaciones proceso, IFeriadoRepositorio feriados, long inst, CancellationToken ct)
    {
        var festivos = await feriados.FechasActivasAsync(inst, proceso.Tramos.Min(t => t.FechaDesde.Year), proceso.Tramos.Max(t => t.FechaHasta.Year), ct);
        var dias = new SortedSet<DateOnly>();
        foreach (var t in proceso.Tramos)
            for (var n = t.FechaDesde.DayNumber; n <= t.FechaHasta.DayNumber; n++)
            {
                var f = DateOnly.FromDayNumber(n);
                if (CalendarioHabil.DiasHabiles(f, f, festivos) == 1) dias.Add(f);
            }
        return dias.ToList();
    }

    /// <summary>
    /// Genera la boleta de UNA persona o devuelve el motivo de exclusion. Una boleta colectiva es una Madre normal (cuenta en el saldo, en el
    /// traslape y se reintegra como cualquiera), con FIFO permitirNegativo=true: el faltante se carga al periodo en curso y lo deja negativo.
    /// </summary>
    private static async Task<(SolicitudVacaciones? Boleta, string? Motivo)> GenerarBoletaAsync(long inst, long personaId, long procesoId, IReadOnlyList<DateOnly> fechas,
        Usuario actor, AlcanceVisible visible, IPersonaRepositorio personas, ISaldoVacacionesServicio saldos, ISolicitudVacacionesRepositorio solicitudes,
        IReloj reloj, CancellationToken ct)
    {
        if (await personas.ObtenerAsync(inst, personaId, ct) is not { } persona) return (null, "La persona no existe.");
        if (persona.Estado != EstadoPersona.Activo) return (null, "La persona no est\u00e1 activa.");
        if (!visible.Permite(persona.UnidadId)) return (null, "La persona est\u00e1 fuera de su alcance.");
        if (fechas.Count == 0) return (null, "Las fechas no tienen d\u00edas h\u00e1biles.");
        if (await solicitudes.SolapaDiasAsync(inst, personaId, fechas, ct)) return (null, "Tiene una boleta de vacaciones que se traslapa con esas fechas.");

        var tope = reloj.HoyCR().AddYears(VacacionesEndpoints.HorizonteAnios);
        var corte = fechas[0] > tope ? tope : fechas[0];
        var saldo = await saldos.CalcularAsync(inst, personaId, corte, ct);
        if (!saldo.TienePrograma) return (null, "La persona no tiene programa de vacaciones asignado.");
        if (saldo.Periodos.Count == 0) return (null, "La persona no tiene periodos de vacaciones.");

        // El periodo en curso es el que no ha cerrado; si por una fecha de corte pasada ninguno lo esta, el mas reciente hace de en curso
        // (AsignadorFifo con permitirNegativo exige exactamente uno al menos: nunca puede lanzar por falta de en curso).
        var ultimo = saldo.Periodos.Max(p => p.AnioOrdinal);
        var hayEnCurso = saldo.Periodos.Any(p => !p.Cerrado);
        var fifo = AsignadorFifo.Asignar(
            saldo.Periodos.Select(p => new SaldoPeriodoFifo(p.PeriodoId, p.Disponible, hayEnCurso ? !p.Cerrado : p.AnioOrdinal == ultimo)).ToList(),
            fechas.Select(f => (f, 1m)).ToList(), permitirNegativo: true);

        var ahora = DateTimeOffset.UtcNow;
        var s = new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = personaId, FechaDesde = fechas[0], FechaHasta = fechas[^1], DiasHabiles = fechas.Count,
            Tipo = TipoBoleta.Madre, ProcesoColectivoId = procesoId, Estado = EstadoSolicitud.Solicitada, SolicitadoPor = actor.Id, FechaCreacion = ahora,
        };
        // Un dia puede caer dos veces en el periodo en curso (parte con saldo positivo y el resto en negativo): el indice
        // (solicitud, fecha, periodo) es unico, asi que se funden en una sola fila.
        var filas = fifo.Asignaciones.GroupBy(x => (x.Fecha, x.PeriodoId))
            .Select(g => new DiaVacaciones { InstitucionId = inst, Fecha = g.Key.Fecha, Fraccion = g.Sum(x => x.Fraccion), PeriodoId = g.Key.PeriodoId }).ToList();
        var movimientos = fifo.Asignaciones.GroupBy(x => x.PeriodoId).Select(g => new MovimientoVacaciones
        {
            InstitucionId = inst, PeriodoId = g.Key, Tipo = TipoMovimiento.Consumo, Dias = g.Sum(x => x.Fraccion), Fecha = ahora, CreadoPor = actor.Id,
        }).ToList();
        await solicitudes.CrearConDiasAsync(s, filas, movimientos, actor.Id, ct);
        return (s, null);
    }

    private static async Task<IReadOnlyList<BoletaColectivaDto>> BoletasDtoAsync(IEnumerable<SolicitudVacaciones> boletas, long inst, IPersonaRepositorio personas,
        Dictionary<long, string> cache, CancellationToken ct)
    {
        var lista = new List<BoletaColectivaDto>();
        foreach (var b in boletas.OrderBy(b => b.PersonaId))
        {
            if (!cache.TryGetValue(b.PersonaId, out var nombre))
            {
                var p = await personas.ObtenerAsync(inst, b.PersonaId, ct);
                cache[b.PersonaId] = nombre = p is null ? "" : string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x)));
            }
            lista.Add(new BoletaColectivaDto(b.Id, b.PersonaId, nombre, b.FechaDesde, b.FechaHasta, b.DiasHabiles, b.Estado.ToString()));
        }
        return lista;
    }

    private static async Task<ColectivaDto> DtoAsync(ProcesoColectivoVacaciones p, long inst, IProcesoColectivoRepositorio procesos, IPersonaRepositorio personas, CancellationToken ct)
    {
        var boletas = await procesos.BoletasAsync(inst, p.Id, ct);
        return new ColectivaDto(p.Id, p.Nombre, p.Estado.ToString(), p.GeneradoPor, p.FechaCreacion, p.AprobadoPor, p.FechaResolucion, p.Observacion,
            p.Tramos.OrderBy(t => t.FechaDesde).Select(t => new TramoAlta(t.FechaDesde, t.FechaHasta)).ToList(),
            p.Participantes.Select(x => x.PersonaId).OrderBy(x => x).ToList(),
            await BoletasDtoAsync(boletas, inst, personas, [], ct),
            p.Participantes.Where(x => x.MotivoExclusion is not null).OrderBy(x => x.PersonaId).Select(x => new Excluido(x.PersonaId, x.MotivoExclusion!)).ToList());
    }
}
