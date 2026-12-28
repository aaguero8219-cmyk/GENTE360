using Gente360.Api.Seguridad;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Documentos;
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
        string? ResueltoPor, DateTimeOffset? FechaResolucion, string? MotivoResolucion,
        long? MotivoId = null, string? MotivoNombre = null, string? PersonaNombre = null);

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

    /// <summary>Marca real del dia para quien resuelve: con ubicacion, sitio y distancia (metros) al centro del sitio.</summary>
    public sealed record MarcaContextoDto(long Id, TipoMarca Tipo, OrigenMarca Origen, DateTimeOffset Momento,
        double? Latitud, double? Longitud, int? ExactitudMetros, bool? DentroDelSitio, long? SitioTrabajoId, int? DistanciaMetros);

    /// <summary>Estado calculado del dia. Fuente: "Snapshot" (dia_asistencia) o "EnVivo" (calculadora, si aun no hay snapshot).</summary>
    public sealed record DiaContextoDto(EstadoDia Estado, string Fuente, TimeOnly? HoraEntradaEfectiva, TimeOnly? HoraSalidaEfectiva,
        int? MinutosTarde, int? MinutosSalidaTemprana, string? Cobertura, bool Justificado);

    /// <summary>Horario esperado efectivo del dia y tolerancias (null en dias sin horario).</summary>
    public sealed record JornadaContextoDto(TimeOnly? EntradaEsperada, TimeOnly? SalidaEsperada,
        int? ToleranciaEntradaMinutos, int? ToleranciaSalidaMinutos);

    public sealed record SitioContextoDto(long Id, string Nombre, double Latitud, double Longitud, int RadioMetros);

    /// <summary>Metadatos de un adjunto de la solicitud; se descarga por /asistencia/solicitudes/{id}/adjuntos/{docId}.</summary>
    public sealed record AdjuntoContextoDto(long Id, string Nombre, long TamanoBytes);

    /// <summary>Contexto real del dia de una solicitud, para decidir con evidencia: marcas, estado, jornada, ubicacion/distancia y adjuntos.</summary>
    public sealed record ContextoSolicitudDto(SolicitudBandejaDto Solicitud, string PersonaNombre, DiaContextoDto Dia,
        JornadaContextoDto Jornada, IReadOnlyList<MarcaContextoDto> Marcas, SitioContextoDto? Sitio, string Ubicacion,
        IReadOnlyList<AdjuntoContextoDto> Adjuntos);

    private const string EntidadSolicitud = "solicitudasistencia";
    private const int MaxHistorico = 200;

    private static SolicitudBandejaDto Dto(SolicitudAsistencia s, long? unidadId, IReadOnlyDictionary<long, string>? motivos = null,
        string? personaNombre = null) => new(s.Id, s.PersonaId, unidadId, s.Fecha, s.Tipo,
        s.HoraEntradaPropuesta, s.HoraSalidaPropuesta, s.Motivo, s.Estado, s.ResueltoPor, s.FechaResolucion, s.MotivoResolucion,
        s.MotivoId, s.MotivoId is { } m && motivos is not null && motivos.TryGetValue(m, out var n) ? n : null, personaNombre);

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

        // Pendientes (estado=Solicitada) o HISTORICO (historico=true: aprobadas y rechazadas, la mas reciente primero, tope 200).
        // Mismo alcance y separacion de deberes en ambas vistas.
        g.MapGet("/solicitudes", async (EstadoSolicitudAsistencia? estado, bool? historico, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, IAlcancePoblacion alcance, IMotivoAsistenciaRepositorio motivosRepo, CancellationToken ct) =>
        {
            var (inst, actor) = await ActorAsync(http, ctx, ct);
            var aut = http.RequestServices.GetRequiredService<IAutorizacion>();
            if (actor is null || !(aut.Puede(actor, "asistencia", "ver") || aut.Puede(actor, "asistencia", "resolver")))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (estado is { } e && !Enum.IsDefined(e)) return Results.BadRequest(new { error = "Estado inv\u00e1lido." });

            var visible = await alcance.ResolverAsync(actor, inst, ct);
            var filas = await solicitudes.BandejaAsync(inst, historico == true ? null : estado, ct);
            var visibles = filas.Where(f => f.Solicitud.InstitucionId == inst && visible.Permite(f.UnidadId) && !EsPropia(actor, f.Solicitud));
            // Incluye motivos inactivos: una solicitud vieja conserva el nombre del motivo que se eligio.
            var motivos = (await motivosRepo.ListarAsync(inst, ct)).ToDictionary(m => m.Id, m => m.Nombre);
            if (historico == true)
                return Results.Ok(visibles
                    .Where(f => f.Solicitud.Estado is EstadoSolicitudAsistencia.Aprobada or EstadoSolicitudAsistencia.Rechazada)
                    .OrderByDescending(f => f.Solicitud.FechaResolucion).ThenByDescending(f => f.Solicitud.Id)
                    .Take(MaxHistorico).Select(f => Dto(f.Solicitud, f.UnidadId, motivos, f.PersonaNombre)).ToList());
            return Results.Ok(visibles.Select(f => Dto(f.Solicitud, f.UnidadId, motivos, f.PersonaNombre)).ToList());
        });

        // Contexto del dia para resolver: mismas barreras que resolver (institucion, no propia, alcance o delegado vigente).
        g.MapGet("/solicitudes/{id:long}/contexto", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance,
            CalculadoraAsistencia calculadora, IDiaAsistenciaRepositorio diasRepo, IMarcaRepositorio marcasRepo,
            ISitioTrabajoRepositorio sitios, IDocumentoRepositorio documentos, IMotivoAsistenciaRepositorio motivosRepo, CancellationToken ct) =>
        {
            var acceso = await AccesoSolicitudAsync(id, http, ctx, solicitudes, personas, alcance, ct);
            if (acceso.Error is not null) return acceso.Error;
            var (inst, s, solicitante) = (acceso.Inst, acceso.Solicitud!, acceso.Solicitante!);

            var marcas = (await marcasRepo.DelDiaAsync(inst, s.PersonaId, s.Fecha, ct)).Where(m => m.InstitucionId == inst).ToList();
            var sitiosPorId = new Dictionary<long, SitioTrabajo>();
            foreach (var sid in marcas.Where(m => m.SitioTrabajoId is not null).Select(m => m.SitioTrabajoId!.Value).Distinct())
                if (await sitios.ObtenerAsync(inst, sid, ct) is { } st && st.InstitucionId == inst) sitiosPorId[sid] = st;
            var marcasDto = marcas.OrderBy(m => m.Momento).Select(m =>
            {
                int? distancia = null;
                if (m is { Latitud: { } la, Longitud: { } lo, SitioTrabajoId: { } sid } && sitiosPorId.TryGetValue(sid, out var st))
                    distancia = (int)Math.Round(EvaluadorGeocerca.DistanciaMetros(la, lo, st.Latitud, st.Longitud));
                return new MarcaContextoDto(m.Id, m.Tipo, m.Origen, m.Momento, m.Latitud, m.Longitud, m.ExactitudMetros,
                    m.DentroDelSitio, m.SitioTrabajoId, distancia);
            }).ToList();
            var sitio = sitiosPorId.Values.OrderBy(x => x.Id).FirstOrDefault();

            // Estado: el snapshot manda; sin snapshot, la calculadora en vivo. La jornada (horario esperado) siempre sale de la calculadora.
            var vivo = (await calculadora.CalcularAsync(inst, s.PersonaId, s.Fecha, s.Fecha, ct)).FirstOrDefault(x => x.Fecha == s.Fecha);
            var snap = await diasRepo.ObtenerAsync(inst, s.PersonaId, s.Fecha, ct);
            var dia = snap is not null && snap.InstitucionId == inst
                ? new DiaContextoDto(snap.Estado, "Snapshot", snap.HoraEntradaEfectiva, snap.HoraSalidaEfectiva, snap.MinutosTarde,
                    snap.MinutosSalidaTemprana, snap.Cobertura, snap.Justificado)
                : new DiaContextoDto(vivo?.Estado ?? EstadoDia.NoLaborable, "EnVivo", vivo?.HoraEntradaEfectiva, vivo?.HoraSalidaEfectiva,
                    vivo?.MinutosTarde, vivo?.MinutosSalidaTemprana, vivo?.Cobertura, vivo?.Justificado ?? false);
            var jornada = new JornadaContextoDto(vivo?.EntradaEsperada, vivo?.SalidaEsperada, vivo?.ToleranciaEntradaMinutos, vivo?.ToleranciaSalidaMinutos);

            var adjuntos = (await documentos.ListarAsync(inst, s.PersonaId, EntidadSolicitud, id, ct))
                .Where(AdjuntoServible).Select(x => new AdjuntoContextoDto(x.Id, x.Nombre, x.TamanoBytes)).ToList();
            var nombre = string.Join(' ', new[] { solicitante.Nombre, solicitante.PrimerApellido, solicitante.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var ubicacion = marcasDto.Any(m => m.DentroDelSitio == false) ? "Fuera" : marcasDto.Any(m => m.DentroDelSitio == true) ? "Dentro" : "Sin";
            var sitioDto = sitio is null ? null : new SitioContextoDto(sitio.Id, sitio.Nombre, sitio.Latitud, sitio.Longitud, sitio.RadioMetros);
            var motivoNombre = s.MotivoId is { } mid ? (await motivosRepo.ObtenerAsync(inst, mid, ct))?.Nombre : null;
            return Results.Ok(new ContextoSolicitudDto(Dto(s, solicitante.UnidadId, null, nombre) with { MotivoNombre = motivoNombre }, nombre, dia, jornada, marcasDto, sitioDto, ubicacion, adjuntos));
        });

        // Descarga de un adjunto de la solicitud por quien la puede resolver (el endpoint de documentos del expediente exige
        // personas.ver y no sirve a una jefatura). Reusa la entrega de Documentos; solo documentos normales amarrados a ESTA solicitud.
        g.MapGet("/solicitudes/{id:long}/adjuntos/{docId:long}", async (long id, long docId, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAsistenciaRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance,
            IDocumentoRepositorio documentos, IAlmacenObjetos almacen, CancellationToken ct) =>
        {
            var acceso = await AccesoSolicitudAsync(id, http, ctx, solicitudes, personas, alcance, ct);
            if (acceso.Error is not null) return acceso.Error;
            var s = acceso.Solicitud!;
            if (await documentos.ObtenerAsync(acceso.Inst, docId, ct) is not { } doc || doc.InstitucionId != acceso.Inst
                || doc.PersonaId != s.PersonaId || doc.EntidadTipo != EntidadSolicitud || doc.EntidadId != id || !AdjuntoServible(doc))
                return Results.NotFound();
            return await DocumentosEndpoints.Descargar(doc, almacen, ct);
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

    /// <summary>Un adjunto de solicitud solo se muestra si es de confidencialidad normal (los demas niveles exigen clearance propia).</summary>
    private static bool AdjuntoServible(Documento d) => d.Confidencialidad == NivelConfidencialidad.Normal;

    /// <summary>
    /// Acceso de LECTURA a una solicitud para quien puede resolverla: permiso ver/resolver, misma institucion, no propia
    /// (se trata como inexistente) y dentro del alcance o delegado vigente HOY. Todo lo demas: 404 (no revela existencia).
    /// </summary>
    private static async Task<(long Inst, SolicitudAsistencia? Solicitud, Persona? Solicitante, IResult? Error)> AccesoSolicitudAsync(
        long id, HttpContext http, ContextoInstitucionPeticion ctx, ISolicitudAsistenciaRepositorio solicitudes,
        IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct)
    {
        var (inst, actor) = await ActorAsync(http, ctx, ct);
        var aut = http.RequestServices.GetRequiredService<IAutorizacion>();
        if (actor is null || !(aut.Puede(actor, "asistencia", "ver") || aut.Puede(actor, "asistencia", "resolver")))
            return (0, null, null, Results.StatusCode(StatusCodes.Status403Forbidden));
        if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } s || s.InstitucionId != inst || EsPropia(actor, s))
            return (0, null, null, Results.NotFound());
        if (await personas.ObtenerAsync(inst, s.PersonaId, ct) is not { } solicitante)
            return (0, null, null, Results.NotFound());
        if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, s.PersonaId, personas, alcance, ct)
            && !await EsDelegadoVigenteAsync(http, actor, inst, s, solicitante.UnidadId, ct))
            return (0, null, null, Results.NotFound());
        return (inst, s, solicitante, null);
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
