using Gente360.Api.Seguridad;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Organigrama;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Supervision de asistencia (jefatura / RH): estado del equipo y bandeja de solicitudes con resolucion.
/// Reglas: (1) todo se acota al alcance de poblacion del actor (<see cref="IAlcancePoblacion"/>: su unidad y descendientes;
/// RH = alcance total); (2) nadie resuelve su propia solicitud: se excluye de su bandeja y aprobar/rechazar responde 409,
/// por lo que la solicitud de una jefatura escala a RH; (3) fuera de alcance o de otra institucion responde 404 (no revela
/// existencia). Una unidad sin jefatura no deja la solicitud huerfana: la resuelve RH (alcance total) con asistencia.resolver.
/// </summary>
public static class AsistenciaEndpoints
{
    private const int MaxDiasEquipo = 31;
    private const int TamanoMaximo = 100;

    public sealed record ResolverAlta(string? MotivoResolucion);

    public sealed record SolicitudBandejaDto(long Id, long PersonaId, long? UnidadId, DateOnly Fecha, TipoSolicitudAsistencia Tipo,
        TimeOnly? HoraEntradaPropuesta, TimeOnly? HoraSalidaPropuesta, string Motivo, EstadoSolicitudAsistencia Estado,
        string? ResueltoPor, DateTimeOffset? FechaResolucion, string? MotivoResolucion);

    /// <summary>Marca del dia para el detalle (drill-down): hora, tipo, origen y ubicacion.</summary>
    public sealed record MarcaEquipoDto(long Id, TipoMarca Tipo, OrigenMarca Origen, DateTimeOffset Momento,
        double? Latitud, double? Longitud, int? ExactitudMetros, bool? DentroDelSitio);

    /// <summary>
    /// Dia de una persona. Ubicacion: "Fuera" si alguna marca cayo fuera del sitio, "Dentro" si todas las marcas con dato
    /// cayeron dentro, "Sin" si ninguna tiene dato de geocerca. EnVivo: true solo para HOY cuando su snapshot aun no existe.
    /// </summary>
    public sealed record DiaEquipoDto(DateOnly Fecha, DiaSemana DiaSemana, EstadoDia Estado, TimeOnly? HoraEntradaEfectiva,
        TimeOnly? HoraSalidaEfectiva, int? MinutosTarde, int? MinutosSalidaTemprana, string? Cobertura, bool Justificado,
        string Ubicacion, bool EnVivo, IReadOnlyList<MarcaEquipoDto> Marcas);

    /// <summary>Totales por persona sobre los dias servidos (mismos criterios que el reporte de resumen).</summary>
    public sealed record TotalesEquipoDto(int Tardias, int SalidasTempranas, int AusenciasJustificadas,
        int AusenciasInjustificadas, int MarcasIncompletas, int DiasFueraDelSitio);

    public sealed record EquipoPersonaAsistenciaDto(long PersonaId, string Nombre, long? UnidadId,
        IReadOnlyList<DiaEquipoDto> Dias, TotalesEquipoDto Totales);

    private static DiaSemana ADiaSemana(DateOnly f) => f.DayOfWeek == DayOfWeek.Sunday ? DiaSemana.Domingo : (DiaSemana)(int)f.DayOfWeek;

    private static string UbicacionDia(IReadOnlyList<MarcaEquipoDto> marcas) =>
        marcas.Any(m => m.DentroDelSitio == false) ? "Fuera"
        : marcas.Any(m => m.DentroDelSitio == true) ? "Dentro" : "Sin";

    private static TotalesEquipoDto Totales(IReadOnlyList<DiaEquipoDto> dias)
    {
        int Cuenta(params EstadoDia[] estados) => dias.Count(d => estados.Contains(d.Estado));
        return new TotalesEquipoDto(Cuenta(EstadoDia.Tardia, EstadoDia.TardiaYSalidaTemprana),
            Cuenta(EstadoDia.SalidaTemprana, EstadoDia.TardiaYSalidaTemprana), Cuenta(EstadoDia.AusenteJustificado),
            Cuenta(EstadoDia.AusenteInjustificado), Cuenta(EstadoDia.MarcaIncompleta), dias.Count(d => d.Ubicacion == "Fuera"));
    }

    /// <summary>Conteo de dias por estado en el rango. Un dia con tardia Y salida temprana suma en ambas columnas.</summary>
    public sealed record ResumenPersonaDto(long PersonaId, string Nombre, long? UnidadId, int Tardias, int SalidasTempranas,
        int AusenciasJustificadas, int AusenciasInjustificadas, int MarcasIncompletas);

    public sealed record ResumenUnidadDto(long? UnidadId, int Personas, int Tardias, int SalidasTempranas,
        int AusenciasJustificadas, int AusenciasInjustificadas, int MarcasIncompletas);

    private static SolicitudBandejaDto Dto(SolicitudAsistencia s, long? unidadId) => new(s.Id, s.PersonaId, unidadId, s.Fecha, s.Tipo,
        s.HoraEntradaPropuesta, s.HoraSalidaPropuesta, s.Motivo, s.Estado, s.ResueltoPor, s.FechaResolucion, s.MotivoResolucion);

    /// <summary>Actor autenticado de la institucion actual (doble verificacion contra el contexto); null si no.</summary>
    private static async Task<(long Inst, Usuario? Actor)> ActorAsync(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return (0, null);
        var actor = await ActorHelper.CargarAsync(http, ct);
        return actor is { InstitucionId: not null } && actor.InstitucionId == inst ? (inst, actor) : (0, null);
    }

    /// <summary>Es la solicitud del propio actor (por persona o por quien la registro)? Nadie la resuelve.</summary>
    private static bool EsPropia(Usuario actor, SolicitudAsistencia s) =>
        (actor.PersonaId is { } pid && pid == s.PersonaId)
        || s.SolicitadoPor == actor.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static void MapAsistencia(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/asistencia").RequireAuthorization();

        g.MapGet("/equipo", async (DateOnly desde, DateOnly hasta, long? unidadId, int? pagina, int? tamano,
            HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, IAlcancePoblacion alcance,
            CalculadoraAsistencia calculadora, IDiaAsistenciaRepositorio diasRepo, IMarcaRepositorio marcasRepo, IReloj reloj,
            CancellationToken ct) =>
        {
            var (inst, actor) = await ActorAsync(http, ctx, ct);
            if (actor is null || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "asistencia", "ver"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (hasta < desde || hasta.DayNumber - desde.DayNumber >= MaxDiasEquipo)
                return Results.BadRequest(new { error = "Rango de fechas inv\u00e1lido (m\u00e1ximo 31 d\u00edas)." });

            var visible = await alcance.ResolverAsync(actor, inst, ct);
            var pag = Math.Clamp(pagina ?? 1, 1, 1_000_000);
            var tam = Math.Clamp(tamano ?? 20, 1, TamanoMaximo);
            // El filtro de unidad del cliente solo acota DENTRO del alcance, nunca lo amplia.
            if (unidadId is { } u && !visible.Permite(u))
                return Results.Ok(new { items = Array.Empty<EquipoPersonaAsistenciaDto>(), total = 0, pagina = pag, tamano = tam });
            if (!visible.EsTotal && visible.UnidadIds!.Count == 0)
                return Results.Ok(new { items = Array.Empty<EquipoPersonaAsistenciaDto>(), total = 0, pagina = pag, tamano = tam });

            var r = await personas.BuscarAsync(inst,
                new FiltroPersonas(null, EstadoPersona.Activo, unidadId, pag, tam, visible.UnidadIds), ct);
            // Los dias cerrados salen SIEMPRE del snapshot dia_asistencia (los llenan los procesos diario y por evento).
            // Solo HOY, si su snapshot aun no existe, se calcula en vivo con la calculadora (fuente de verdad).
            var ids = r.Items.Select(p => p.Id).ToList();
            var hoy = reloj.HoyCR();
            var snapshots = await diasRepo.DeRangoAsync(inst, ids, desde, hasta, ct);
            var marcas = await marcasRepo.DeRangoAsync(inst, ids, desde, hasta, ct);
            var snapPorPersona = snapshots.Where(s => s.InstitucionId == inst).ToLookup(s => s.PersonaId);
            var marcasPorPersonaDia = marcas.Where(m => m.InstitucionId == inst)
                .ToLookup(m => (m.PersonaId, m.Fecha), m => new MarcaEquipoDto(m.Id, m.Tipo, m.Origen, m.Momento,
                    m.Latitud, m.Longitud, m.ExactitudMetros, m.DentroDelSitio));

            var items = new List<EquipoPersonaAsistenciaDto>();
            foreach (var p in r.Items)
            {
                var nombre = string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x)));
                var dias = new List<DiaEquipoDto>();
                foreach (var s in snapPorPersona[p.Id].OrderBy(x => x.Fecha))
                {
                    var m = marcasPorPersonaDia[(p.Id, s.Fecha)].ToList();
                    dias.Add(new DiaEquipoDto(s.Fecha, ADiaSemana(s.Fecha), s.Estado, s.HoraEntradaEfectiva, s.HoraSalidaEfectiva,
                        s.MinutosTarde, s.MinutosSalidaTemprana, s.Cobertura, s.Justificado, UbicacionDia(m), false, m));
                }
                if (hoy >= desde && hoy <= hasta && dias.All(d => d.Fecha != hoy))
                {
                    var vivo = (await calculadora.CalcularAsync(inst, p.Id, hoy, hoy, ct)).FirstOrDefault(x => x.Fecha == hoy);
                    if (vivo is not null)
                    {
                        var m = marcasPorPersonaDia[(p.Id, hoy)].ToList();
                        dias.Add(new DiaEquipoDto(hoy, ADiaSemana(hoy), vivo.Estado, vivo.HoraEntradaEfectiva, vivo.HoraSalidaEfectiva,
                            vivo.MinutosTarde, vivo.MinutosSalidaTemprana, vivo.Cobertura, vivo.Justificado, UbicacionDia(m), true, m));
                    }
                }
                items.Add(new EquipoPersonaAsistenciaDto(p.Id, nombre, p.UnidadId, dias, Totales(dias)));
            }
            return Results.Ok(new { items, total = r.Total, pagina = r.Pagina, tamano = r.Tamano });
        });

        // Reporte de resumen: lo que la calculadora reporta por dia, contado por persona y agregado por unidad. No recalcula
        // estados; EnCurso (hoy sin marcas) no cuenta como ausencia. Misma autorizacion y alcance que /equipo.
        g.MapGet("/reportes/resumen", async (DateOnly desde, DateOnly hasta, long? unidadId,
            HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas, IAlcancePoblacion alcance,
            CalculadoraAsistencia calculadora, CancellationToken ct) =>
        {
            var (inst, actor) = await ActorAsync(http, ctx, ct);
            if (actor is null || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "asistencia", "ver"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (hasta < desde || hasta.DayNumber - desde.DayNumber >= MaxDiasEquipo)
                return Results.BadRequest(new { error = "Rango de fechas inv\u00e1lido (m\u00e1ximo 31 d\u00edas)." });

            var vacio = new { desde, hasta, personas = Array.Empty<ResumenPersonaDto>(), unidades = Array.Empty<ResumenUnidadDto>() };
            var visible = await alcance.ResolverAsync(actor, inst, ct);
            // El filtro de unidad del cliente solo acota DENTRO del alcance, nunca lo amplia.
            if (unidadId is { } u && !visible.Permite(u)) return Results.Ok(vacio);
            if (!visible.EsTotal && visible.UnidadIds!.Count == 0) return Results.Ok(vacio);

            var filas = new List<ResumenPersonaDto>();
            for (var pag = 1; ; pag++)
            {
                var r = await personas.BuscarAsync(inst,
                    new FiltroPersonas(null, EstadoPersona.Activo, unidadId, pag, TamanoMaximo, visible.UnidadIds), ct);
                foreach (var p in r.Items)
                {
                    var nombre = string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x)));
                    var dias = await calculadora.CalcularAsync(inst, p.Id, desde, hasta, ct);
                    int Cuenta(params EstadoDia[] estados) => dias.Count(d => estados.Contains(d.Estado));
                    filas.Add(new ResumenPersonaDto(p.Id, nombre, p.UnidadId,
                        Cuenta(EstadoDia.Tardia, EstadoDia.TardiaYSalidaTemprana),
                        Cuenta(EstadoDia.SalidaTemprana, EstadoDia.TardiaYSalidaTemprana),
                        Cuenta(EstadoDia.AusenteJustificado), Cuenta(EstadoDia.AusenteInjustificado), Cuenta(EstadoDia.MarcaIncompleta)));
                }
                if (r.Items.Count == 0 || pag * TamanoMaximo >= r.Total) break;
            }

            var unidades = filas.GroupBy(f => f.UnidadId).OrderBy(x => x.Key)
                .Select(x => new ResumenUnidadDto(x.Key, x.Count(), x.Sum(f => f.Tardias), x.Sum(f => f.SalidasTempranas),
                    x.Sum(f => f.AusenciasJustificadas), x.Sum(f => f.AusenciasInjustificadas), x.Sum(f => f.MarcasIncompletas)))
                .ToList();
            return Results.Ok(new { desde, hasta, personas = filas, unidades });
        });

        g.MapGet("/solicitudes", async (EstadoSolicitudAsistencia? estado, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, IAlcancePoblacion alcance, CancellationToken ct) =>
        {
            var (inst, actor) = await ActorAsync(http, ctx, ct);
            var aut = http.RequestServices.GetRequiredService<IAutorizacion>();
            if (actor is null || !(aut.Puede(actor, "asistencia", "ver") || aut.Puede(actor, "asistencia", "resolver")))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (estado is { } e && !Enum.IsDefined(e)) return Results.BadRequest(new { error = "Estado inv\u00e1lido." });

            var visible = await alcance.ResolverAsync(actor, inst, ct);
            var filas = await solicitudes.BandejaAsync(inst, estado, ct);
            return Results.Ok(filas
                .Where(f => visible.Permite(f.UnidadId) && !EsPropia(actor, f.Solicitud))
                .Select(f => Dto(f.Solicitud, f.UnidadId)).ToList());
        });

        g.MapPost("/solicitudes/{id:long}/aprobar", (long id, ResolverAlta? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance, IVerificadorStepUp stepUp, CancellationToken ct) =>
            Resolver(id, aprobar: true, cuerpo?.MotivoResolucion, http, ctx, solicitudes, personas, alcance, ct, stepUp));

        g.MapPost("/solicitudes/{id:long}/rechazar", (long id, ResolverAlta? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct) =>
            Resolver(id, aprobar: false, cuerpo?.MotivoResolucion, http, ctx, solicitudes, personas, alcance, ct));
    }

    /// <summary>
    /// El actor es suplente vigente HOY (CR) de la jefatura inmediata de la unidad del solicitante, con
    /// delegacion de alcance Todos o PorTramite "asistencia". Solo AMPLIA quien resuelve: no omite separacion de deberes ni
    /// step-up (ya evaluados/aplicados por el llamador). La solicitud de la propia jefatura no la resuelve su suplente:
    /// sigue escalando a RH.
    /// </summary>
    private static async Task<bool> EsDelegadoVigenteAsync(HttpContext http, Usuario actor, long inst, SolicitudAsistencia s,
        long? unidadId, CancellationToken ct)
    {
        if (actor.PersonaId is not { } actorPersona || unidadId is not { } unidad) return false;
        var jefaturas = http.RequestServices.GetRequiredService<IJefaturaUnidadRepositorio>();
        // "Hoy" (momento de la resolucion): se exige autorizacion vigente AHORA, no a la fecha de la solicitud.
        var hoy = http.RequestServices.GetRequiredService<IReloj>().HoyCR();
        if (await jefaturas.VigenteAsync(inst, unidad, hoy, ct) is not { } jefatura
            || jefatura.InstitucionId != inst || jefatura.PersonaId == s.PersonaId) return false;
        var delegaciones = await http.RequestServices.GetRequiredService<IDelegacionRepositorio>()
            .VigentesDeDeleganteAsync(inst, jefatura.PersonaId, hoy, ct);
        return delegaciones.Any(x => x.InstitucionId == inst && x.PersonaSuplenteId == actorPersona
            && (x.Alcance == AlcanceDelegacion.Todos
                || (x.Alcance == AlcanceDelegacion.PorTramite
                    && string.Equals(x.TipoTramite?.Trim(), "asistencia", StringComparison.OrdinalIgnoreCase))));
    }

    private static async Task<IResult> Resolver(long id, bool aprobar, string? motivo, HttpContext http, ContextoInstitucionPeticion ctx,
        ISolicitudAsistenciaRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct, IVerificadorStepUp? stepUp = null)
    {
        var (inst, actor) = await ActorAsync(http, ctx, ct);
        if (actor is null || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, "asistencia", "resolver"))
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        string? m = motivo?.Trim();
        if (!aprobar && (string.IsNullOrEmpty(m) || m.Length > 1000))
            return Results.BadRequest(new { error = "El motivo es obligatorio (m\u00e1ximo 1000 caracteres)." });
        if (m is { Length: > 1000 })
            return Results.BadRequest(new { error = "El motivo admite como m\u00e1ximo 1000 caracteres." });

        // Inexistente o de otra institucion: 404.
        if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } s) return Results.NotFound();
        // La propia solicitud se rechaza ANTES del alcance: la jefatura puede no estar en el alcance de su propia persona
        // (p. ej. sin unidad) y aun asi no debe poder resolverla. Solo revela la existencia de lo que el actor mismo registro.
        if (EsPropia(actor, s))
            return Results.Conflict(new { error = "Separaci\u00f3n de deberes: no se puede resolver la propia solicitud de asistencia." });
        // Fuera de alcance se indistingue de inexistente (404).
        // Aditivo: quien no pasa el alcance de poblacion aun puede resolver si es delegado vigente de la jefatura inmediata.
        if (await personas.ObtenerAsync(inst, s.PersonaId, ct) is not { } solicitante) return Results.NotFound();
        if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, s.PersonaId, personas, alcance, ct)
            && !await EsDelegadoVigenteAsync(http, actor, inst, s, solicitante.UnidadId, ct))
            return Results.NotFound();
        if (s.Estado != EstadoSolicitudAsistencia.Solicitada)
            return Results.Conflict(new { error = $"Transici\u00f3n no permitida desde el estado {s.Estado}." });

        if (aprobar && stepUp is not null && await stepUp.VerificarAsync(http, actor, inst, "asistencia", id, ct) is { } errStepUp) return errStepUp;
        await solicitudes.ResolverAsync(inst, s, aprobar, actor.Id, string.IsNullOrEmpty(m) ? null : m, ct);
        var unidad = (await personas.ObtenerAsync(inst, s.PersonaId, ct))?.UnidadId;
        return Results.Ok(Dto(s, unidad));
    }
}
