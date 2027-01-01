using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Firma;
using Gente360.Dominio.Organigrama;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Firma;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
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
        string? MotivoRechazo, long? NombramientoResultanteId, DateOnly? VigenciaHastaDestino = null, long? PlazaIdDestino = null,
        string? ClaseMovimiento = null, int? EscalaNumero = null);

    public sealed record DetalleDto(SolicitudDto Solicitud, IReadOnlyList<PasoCadenaDto> Cadena);

    public sealed record DocFirmaDto(int Orden, string Estado);
    public sealed record AvancePaqueteDto(string EstadoPaquete, IReadOnlyList<DocFirmaDto> Documentos);
    public sealed record FirmaDto(string? Codigo, string Estado, string? UrlFirma, AvancePaqueteDto? Avance);

    /// <summary>Bloque de salario de una accion salarial (Inc 38): montos como texto "0.00". Solo con planilla.ver o siendo aprobador.</summary>
    public sealed record SalarioAccionDto(int EscalaNumero, string Resultado, string EsquemaAnterior, string EsquemaNuevo, string MontoAnterior,
        string MontoNuevo, DateOnly RigeDesde, DateTimeOffset? AplicadoEn);

    /// <summary>
    /// Detalle con el bloque de firma (Inc 14); <c>Firma</c> es null cuando no hay paquete (flujo viejo o sin firma).
    /// <c>Salario</c> (Inc 38) solo para clases salariales y solo con planilla.ver o siendo aprobador de la cadena.
    /// </summary>
    public sealed record DetalleFirmaDto(SolicitudDto Solicitud, IReadOnlyList<PasoCadenaDto> Cadena, FirmaDto? Firma, SalarioAccionDto? Salario = null);

    /// <summary>Lote de acciones a enviar a firmar (Inc 38): de 1 a 200 ids, sin repetidos.</summary>
    public sealed record IdsAcciones(IReadOnlyList<long>? Ids);
    public sealed record EnvioOk(long Id, string Estado);
    public sealed record EnvioFallido(long Id, string Codigo, string Mensaje);
    public sealed record ResultadoEnvio(IReadOnlyList<EnvioOk> Enviadas, IReadOnlyList<EnvioFallido> NoEnviadas);

    /// <summary>
    /// Resultado por accion de la aprobacion en lote (Inc 38). <c>Codigo</c>: aprobada (el nivel quedo aprobado; si era el ultimo,
    /// <c>Estado</c> dice si se aplico o quedo FirmadaPendienteAplicar) | cancelada_por_categoria (se aprobo el ultimo nivel pero la
    /// persona cambio de categoria salarial: la accion quedo Cancelada y su fila anulada) | no_encontrada | clase_no_admitida |
    /// no_es_aprobador | estado_invalido | misma_persona | error (falla inesperada de esa accion; el lote sigue). <c>Estado</c>: el
    /// de la accion despues (null si no se encontro o no se pudo leer).
    /// </summary>
    public sealed record LoteItem(long Id, string Codigo, string? Estado);
    public sealed record ResultadoLote(IReadOnlyList<LoteItem> Resultados);
    private const int MaximoLoteAprobar = 50;

    /// <summary>Tramite con que una delegacion PorTramite cubre el envio de acciones de personal (Inc 21).</summary>
    private const string TramiteAccion = "accion_personal";
    private const int MaximoLote = 200;

    public sealed record MotivoRechazo(string? Motivo);

    /// <summary>EntidadTipo con que la SolicitudFirma liga a una accion de personal (ver RubricaCallbackEndpoints).</summary>
    private const string EntidadFirma = "accion_personal";

    public sealed record TipoAccionLista(long Id, string Nombre, string Codigo, string Clase);

    public static void MapAccionesPersonal(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/acciones-personal").RequireAuthorization();

        g.MapGet("/tipos-accion", async (ContextoInstitucionPeticion ctx, ITipoAccionPersonalRepositorio repo, CancellationToken ct) =>
            Results.Ok((await repo.ListarAsync(ctx.InstitucionId!.Value, true, ct))
                .Where(t => !t.Clase.EsSalarial()) // Inc 38: las salariales las genera la escala, no se proponen a mano
                .Select(t => new TipoAccionLista(t.Id, t.Nombre, t.Codigo, t.Clase.ToString())).ToList()));

        g.MapPost("/", async (AccionAlta a, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            IAlcancePoblacion alcance, ITipoAccionPersonalRepositorio tipos, ITipoAprobacionRepositorio aprobaciones,
            INombramientoRepositorio nombramientos, ISolicitudAccionPersonalRepositorio solicitudes, IReloj reloj,
            IOptions<RubricaOpciones> rubricaOpc, ISolicitudFirmaRepositorio firmas, IGeneradorResolucionAccionPdf generador,
            TimeProvider tiempo, CancellationToken ct) =>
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
            // Inc 38: aumento por escala y actualizacion de informacion no se crean a mano (se responde antes de leer el vigente).
            if (tipo.Clase.EsSalarial()) return Results.Conflict(new { error = ReglasMovimiento.ErrorClaseSalarial });
            var cadena = await aprobaciones.ObtenerAsync(inst, tipo.TipoAprobacionId, ct);
            if (cadena is null || cadena.Value.Pasos.Count == 0)
                return Results.Conflict(new { error = "El tipo de aprobaci\u00f3n del tipo de acci\u00f3n no tiene pasos." });

            // La pr\u00f3rroga debe traer el nuevo fin de vigencia (400, igual que cualquier campo obligatorio faltante).
            if (tipo.Clase == ClaseMovimiento.Prorroga && destino.VigenciaHastaDestino is null)
                return Invalido("vigenciaHastaDestino", "La pr\u00f3rroga exige la nueva fecha de fin de vigencia.");

            var vigente = await nombramientos.VigenteEnAsync(inst, destino.PersonaId, reloj.HoyCR(), ct);
            var (ok, mensaje) = ReglasMovimiento.Validar(tipo.Clase, destino, vigente);
            if (!ok) return Results.Conflict(new { error = mensaje });

            // Firma por la cadena (Inc 14, 7.2): con Rubrica:Habilitado=true, proponer genera la resolucion, crea el paquete
            // RUBRICA con la cadena como firmantes en secuencia y deja la accion EnFirma. Apagado -> flujo viejo intacto.
            if (rubricaOpc.Value.Habilitado)
                return await ProponerEnFirma(http, inst, actor, destino, tipo, solicitudes, firmas, generador, rubricaOpc.Value, tiempo, ct);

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

        // Seguimiento: el proponente ve las suyas; el admin de institucion, las de toda la institucion. Inc 38: con
        // planilla.calcular, el filtro PendienteEnviar lista todas las de la institucion. Nunca lleva montos.
        g.MapGet("/", async (string? estado, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, ITipoAccionPersonalRepositorio tipos, CancellationToken ct) =>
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
            if (filtro == EstadoSolicitudAccion.PendienteEnviar && await PlanillaReservada.PuedeAsync(http, "calcular", ct))
                lista = await solicitudes.ListarPorInstitucionAsync(inst, filtro, ct);
            else if (ActorHelper.EsAdminInstitucion(actor)) lista = await solicitudes.ListarPorInstitucionAsync(inst, filtro, ct);
            else
            {
                lista = await solicitudes.ListarPorProponenteAsync(inst, actor.Id, ct);
                if (filtro is { } f) lista = lista.Where(s => s.Estado == f).ToList();
            }
            var clases = (await tipos.ListarAsync(inst, false, ct)).ToDictionary(t => t.Id, t => t.Clase);
            return Results.Ok(lista.Select(s => Dto(s, clases.TryGetValue(s.TipoAccionPersonalId, out var c) ? c : null)).ToList());
        });

        g.MapGet("/{id:long}", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, ITipoAccionPersonalRepositorio tipos, IOptions<RubricaOpciones> rubricaOpc,
            CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            // Visible para el proponente, el admin o un aprobador de la cadena; el resto no ve que exista.
            // Inc 38: una accion salarial la ve tambien quien tiene planilla.calcular (la envia a firmar).
            var esAprobador = actor.PersonaId is { } pid && det.Cadena.Any(c => c.AprobadorPersonaId == pid);
            var clase = (await tipos.ObtenerAsync(inst, det.Solicitud.TipoAccionPersonalId, ct))?.Clase;
            var salarial = clase?.EsSalarial() == true;
            if (!ActorHelper.EsAdminInstitucion(actor) && det.Solicitud.SolicitadoPor != actor.Id && !esAprobador
                && !(salarial && await PlanillaReservada.PuedeAsync(http, "calcular", ct)))
                return Results.NotFound();
            var cadena = det.Cadena.OrderBy(c => c.Orden).ThenBy(c => c.AprobadorPersonaId)
                .Select(c => new PasoCadenaDto(c.Orden, c.AprobadorPersonaId, c.Estado.ToString(), c.Fecha, c.Motivo)).ToList();

            // Con firma activa se expone la urlFirma y, bajo demanda, el avance del paquete (RUBRICA solo avisa al CERRAR).
            FirmaDto? firma = null;
            if (await solicitudes.UltimaFirmaAccionAsync(inst, id, ct) is { } sf)
            {
                AvancePaqueteDto? avance = null;
                if (sf.CodigoRubrica is { } codigo && http.RequestServices.GetService<IClienteRubrica>() is { } cliente)
                {
                    try
                    {
                        var estado = await cliente.ObtenerEstadoAsync(codigo, ct);
                        avance = new AvancePaqueteDto(estado.Estado,
                            estado.Documentos.Select(d => new DocFirmaDto(d.Orden, d.Estado)).ToList());
                    }
                    catch (ErrorRubricaException) { /* avance best-effort: el estado autoritativo llega por callback */ }
                }
                // Inc 38: en las salariales el enlace de firma solo lo recibe un firmante (aprobador de la cadena), nunca el remitente,
                // el admin ni quien calcula planilla sin estar en la cadena.
                // El codigo del paquete tambien se oculta: con el se reconstruye el enlace.
                var conEnlace = !salarial || esAprobador;
                firma = new FirmaDto(conEnlace ? sf.CodigoRubrica : null, sf.Estado.ToString(),
                    conEnlace ? UrlFirma(rubricaOpc.Value, sf) : null, avance);
            }

            // Montos (Inc 38): solo clases salariales, y solo con planilla.ver (sin bypass de admin) o siendo aprobador de la cadena.
            SalarioAccionDto? salario = null;
            if (salarial && (esAprobador || await PlanillaReservada.PuedeAsync(http, "ver", ct)))
                salario = await SalarioAsync(http, inst, id, ct);
            return Results.Ok(new DetalleFirmaDto(Dto(det.Solicitud, clase), cadena, firma, salario));
        });

        g.MapPost("/{id:long}/cancelar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, ITipoAccionPersonalRepositorio tipos, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            var propia = det.Solicitud.SolicitadoPor == actor.Id || ActorHelper.EsAdminInstitucion(actor);
            var salarial = (await tipos.ObtenerAsync(inst, det.Solicitud.TipoAccionPersonalId, ct))?.Clase.EsSalarial() == true;
            if (det.Solicitud.Estado == EstadoSolicitudAccion.FirmadaPendienteAplicar && salarial)
            {
                // Revision T9 (I-2): la accion salarial firmada que no se puede aplicar (conflicto sin salida legal) la cancela
                // solo quien tiene planilla.calcular (sin bypass de admin), con motivo obligatorio; su fila se anula y libera a la persona.
                if (!await PlanillaReservada.PuedeAsync(http, "calcular", ct))
                    return propia ? Results.StatusCode(StatusCodes.Status403Forbidden) : Results.NotFound();
                MotivoRechazo? cuerpo = null;
                if (http.Request.HasJsonContentType())
                {
                    try { cuerpo = await http.Request.ReadFromJsonAsync<MotivoRechazo>(ct); }
                    catch (JsonException) { }
                }
                var motivo = cuerpo?.Motivo?.Trim();
                if (string.IsNullOrEmpty(motivo) || motivo.Length > 1000)
                    return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
                return await solicitudes.CancelarAsync(inst, id, actor.Id, ct, estadoEsperado: det.Solicitud.Estado, motivo: motivo) switch
                {
                    ResultadoResolucionAccion.Resuelta => Results.NoContent(),
                    ResultadoResolucionAccion.NoEncontrada => Results.NotFound(),
                    _ => Results.Conflict(new { error = "La acci\u00f3n de personal ya no est\u00e1 pendiente de aplicar." }),
                };
            }
            if (det.Solicitud.Estado == EstadoSolicitudAccion.PendienteEnviar)
            {
                // Inc 38: una accion pendiente de enviar la cancela quien tiene planilla.calcular (quien la envia a firmar).
                if (!await PlanillaReservada.PuedeAsync(http, "calcular", ct))
                    return propia ? Results.StatusCode(StatusCodes.Status403Forbidden) : Results.NotFound();
            }
            else if (salarial && det.Solicitud.Estado == EstadoSolicitudAccion.EnAprobacion)
            {
                // Revision final (I-1): una salarial en aprobacion la cancela quien la envio o quien tiene planilla.calcular; sin
                // bypass de administracion (tampoco para una administradora que es la destinataria).
                if (det.Solicitud.SolicitadoPor != actor.Id && !await PlanillaReservada.PuedeAsync(http, "calcular", ct))
                    return propia ? Results.StatusCode(StatusCodes.Status403Forbidden) : Results.NotFound();
            }
            else if (!propia) return Results.NotFound();
            // La autorizacion depende del estado leido: se cancela solo si sigue en ese estado (TOCTOU, revision T8).
            return await solicitudes.CancelarAsync(inst, id, actor.Id, ct, estadoEsperado: det.Solicitud.Estado) switch
            {
                ResultadoResolucionAccion.Resuelta => Results.NoContent(),
                ResultadoResolucionAccion.NoEncontrada => Results.NotFound(),
                _ => Results.Conflict(new { error = "Solo se puede cancelar una acci\u00f3n de personal en aprobaci\u00f3n o pendiente de enviar." }),
            };
        });

        // Inc 38: enviar a firmar en lote las acciones generadas por la escala (PendienteEnviar). Cada una en su transaccion.
        g.MapPost("/enviar", async (IdsAcciones? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, ITipoAccionPersonalRepositorio tipos, IDelegacionRepositorio delegaciones,
            IReloj reloj, IOptions<RubricaOpciones> rubricaOpc, ISolicitudFirmaRepositorio firmas, IGeneradorResolucionAccionPdf generador,
            TimeProvider tiempo, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (!await PlanillaReservada.PuedeAsync(http, "calcular", ct)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var ids = cuerpo?.Ids;
            if (ids is null || ids.Count is 0 or > MaximoLote || ids.Distinct().Count() != ids.Count)
                return Invalido("ids", "Indique de 1 a 200 acciones, sin repetir.");

            var hoy = reloj.HoyCR();
            var enviadas = new List<EnvioOk>();
            var fallidas = new List<EnvioFallido>();
            foreach (var id in ids.Order())
            {
                var det = await solicitudes.ObtenerAsync(inst, id, ct);
                var tipo = det is null ? null : await tipos.ObtenerAsync(inst, det.Solicitud.TipoAccionPersonalId, ct);
                if (det is null || tipo is null || !tipo.Clase.EsSalarial())
                {
                    fallidas.Add(new EnvioFallido(id, "no_encontrada", "La acci\u00f3n de personal no existe."));
                    continue;
                }
                if (det.Solicitud.Estado != EstadoSolicitudAccion.PendienteEnviar)
                {
                    fallidas.Add(new EnvioFallido(id, "estado_invalido", "La acci\u00f3n de personal no est\u00e1 pendiente de enviar."));
                    continue;
                }
                var pasosTipo = await solicitudes.PasosDelTipoAsync(inst, tipo.Id, ct);
                if (pasosTipo.Count == 0)
                {
                    fallidas.Add(new EnvioFallido(id, "sin_pasos", "El tipo de aprobaci\u00f3n del tipo de acci\u00f3n no tiene pasos."));
                    continue;
                }

                // Suplentes (decision del plan): solo resuelven este conflicto; la cadena de acciones no aplica delegaciones.
                var suplentes = new Dictionary<long, long>();
                foreach (var persona in new[] { actor.PersonaId, (long?)det.Solicitud.PersonaId })
                    if (persona is { } p && !suplentes.ContainsKey(p) && pasosTipo.Any(x => x.AprobadorPersonaId == p)
                        && await SuplenteAsync(delegaciones, inst, p, hoy, ct) is { } suplente)
                        suplentes[p] = suplente;

                var (pasos, conflicto) = CadenaEnvio.Resolver(pasosTipo, actor.PersonaId, det.Solicitud.PersonaId, suplentes);
                if (conflicto != ConflictoEnvio.Ninguno)
                {
                    var (codigo, mensaje) = conflicto switch
                    {
                        ConflictoEnvio.RemitenteEnCadena => ("remitente_en_cadena",
                            "Quien env\u00eda la acci\u00f3n est\u00e1 en la cadena de aprobaci\u00f3n y no puede firmarla: use otro remitente o registre una delegaci\u00f3n de aprobaci\u00f3n."),
                        ConflictoEnvio.DestinatarioEnCadena => ("destinatario_en_cadena",
                            "La persona destinataria est\u00e1 en la cadena de aprobaci\u00f3n y no puede firmar su propia acci\u00f3n: use otro remitente o registre una delegaci\u00f3n de aprobaci\u00f3n."),
                        _ => ("sin_pasos", "El tipo de aprobaci\u00f3n del tipo de acci\u00f3n no tiene pasos."),
                    };
                    if (conflicto != ConflictoEnvio.SinPasos) await solicitudes.MarcarNoEnviadaAsync(inst, id, mensaje, ct);
                    fallidas.Add(new EnvioFallido(id, codigo, mensaje));
                    continue;
                }

                // Por cualquier camino, una accion sin salario reconocido vivo (anulado o inexistente) no se envia.
                if (await FilaSalarialVivaAsync(http, inst, id, ct) is not { } fila)
                {
                    fallidas.Add(new EnvioFallido(id, "sin_salario_reconocido",
                        "La acci\u00f3n no tiene un salario reconocido vigente: se anul\u00f3 o no existe."));
                    continue;
                }

                // Con RUBRICA (§7.4): cada accion es un documento (la resolucion salarial) que la cadena firma alla.
                if (rubricaOpc.Value.Habilitado)
                {
                    var fallo = await EnviarEnFirmaAsync(http, inst, actor, det.Solicitud, tipo, pasos, fila, solicitudes, firmas, generador,
                        rubricaOpc.Value, tiempo, logs.CreateLogger("AccionesPersonal.Enviar"), ct);
                    if (fallo is null) enviadas.Add(new EnvioOk(id, EstadoSolicitudAccion.EnFirma.ToString()));
                    else fallidas.Add(fallo);
                    continue;
                }

                // Sin RUBRICA: cadena por clave (EnAprobacion).
                if (await solicitudes.EnviarAsync(inst, id, pasos, actor.Id, solicitudFirmaId: null, ct))
                    enviadas.Add(new EnvioOk(id, EstadoSolicitudAccion.EnAprobacion.ToString()));
                else
                    fallidas.Add(new EnvioFallido(id, "estado_invalido", "La acci\u00f3n de personal no est\u00e1 pendiente de enviar."));
            }
            return Results.Ok(new ResultadoEnvio(enviadas, fallidas));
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
            ISolicitudAccionPersonalRepositorio solicitudes, ITipoAccionPersonalRepositorio tipos, IOptions<RubricaOpciones> rubricaOpc,
            IVerificadorStepUp stepUp, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            // Con la firma activa, la resolucion se firma en RUBRICA: el aprobar por clic ya no resuelve (se redirige).
            if (det.Solicitud.Estado == EstadoSolicitudAccion.EnFirma)
            {
                if (!VisibleParaResolver(actor, det)) return Results.NotFound();
                var firma = await solicitudes.UltimaFirmaAccionAsync(inst, id, ct);
                // Inc 38: en las salariales el enlace solo va a un firmante (el admin fuera de la cadena no lo recibe).
                var salarialFirma = (await tipos.ObtenerAsync(inst, det.Solicitud.TipoAccionPersonalId, ct))?.Clase.EsSalarial() == true;
                var firmante = actor.PersonaId is { } fp && det.Cadena.Any(c => c.AprobadorPersonaId == fp);
                return Results.Conflict(new { error = "Esta acci\u00f3n se firma digitalmente en R\u00daBRICA; el aprobar por clic no aplica.",
                    urlFirma = !salarialFirma || firmante ? UrlFirma(rubricaOpc.Value, firma) : null });
            }
            var salarial = (await tipos.ObtenerAsync(inst, det.Solicitud.TipoAccionPersonalId, ct))?.Clase.EsSalarial() == true;
            if (Elegibilidad(actor, det, salarial) is { } err) return err;
            if (await stepUp.VerificarAsync(http, actor, inst, "accion_personal", id, ct) is { } errStepUp) return errStepUp;
            return await Finalizar(await solicitudes.AprobarAsync(inst, id, actor.PersonaId, actor.Id, ct), inst, id, solicitudes, ct);
        });

        // Inc 38: aprobar en lote las acciones de escala con UNA confirmacion de identidad (step-up). Sin bypass de administracion:
        // cada una la aprueba solo el aprobador de su nivel actual; nunca el proponente ni la persona destinataria.
        g.MapPost("/aprobar-lote", async (IdsAcciones? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, ITipoAccionPersonalRepositorio tipos, IVerificadorStepUp stepUp,
            ILoggerFactory logs, Gente360DbContext db, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var ids = cuerpo?.Ids;
            if (ids is null || ids.Count is 0 or > MaximoLoteAprobar || ids.Distinct().Count() != ids.Count)
                return Invalido("ids", "Indique de 1 a 50 acciones, sin repetir.");
            // La bitacora del step-up lleva la lista COMPLETA de ids (revision T9, M-4).
            if (await stepUp.VerificarAsync(http, actor, inst, "accion_personal_lote", ids.Min(), ct, ids) is { } errStepUp) return errStepUp;

            var resultados = new List<LoteItem>();
            foreach (var id in ids.Order())
            {
                // Revision T9 (I-3): un error inesperado en una NO esconde las ya aprobadas detras de un 500: se reporta y se sigue.
                try { resultados.Add(await AprobarDelLoteAsync(id)); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logs.CreateLogger("AccionesPersonal.AprobarLote").LogError(ex,
                        "Error al aprobar en lote la accion de personal {AccionId} de la institucion {InstitucionId}.", id, inst);
                    db.ChangeTracker.Clear(); // nada de lo que la fallida dejo rastreado se arrastra a la siguiente
                    string? estado = null;
                    try { estado = (await solicitudes.ObtenerAsync(inst, id, ct))?.Solicitud.Estado.ToString(); }
                    catch (Exception ex2) when (ex2 is not OperationCanceledException) { }
                    resultados.Add(new LoteItem(id, "error", estado));
                }
            }
            return Results.Ok(new ResultadoLote(resultados));

            async Task<LoteItem> AprobarDelLoteAsync(long id)
            {
                var det = await solicitudes.ObtenerAsync(inst, id, ct);
                if (det is null) return new LoteItem(id, "no_encontrada", null);
                var s = det.Solicitud;
                var tipo = await tipos.ObtenerAsync(inst, s.TipoAccionPersonalId, ct);
                if (tipo is null || !tipo.Clase.EsSalarial()) return new LoteItem(id, "clase_no_admitida", s.Estado.ToString());
                if (actor.PersonaId is not { } pid
                    || !det.Cadena.Any(c => c.Orden == s.NivelActual && c.AprobadorPersonaId == pid && c.Estado == EstadoPasoAprobacion.Pendiente))
                    return new LoteItem(id, "no_es_aprobador", s.Estado.ToString());
                if (s.Estado != EstadoSolicitudAccion.EnAprobacion) return new LoteItem(id, "estado_invalido", s.Estado.ToString());
                if (s.SolicitadoPor == actor.Id || s.PersonaId == pid) return new LoteItem(id, "misma_persona", s.Estado.ToString());

                var r = await solicitudes.AprobarAsync(inst, id, pid, actor.Id, ct);
                var final = (await solicitudes.ObtenerAsync(inst, id, ct))?.Solicitud.Estado;
                var estado = final?.ToString();
                return new LoteItem(id, r switch
                {
                    // Revision final (M-1): la aprobacion del ultimo nivel quedo, pero la aplicacion vio que la persona cambio de
                    // categoria y la accion se cancelo: no se informa como aprobada.
                    ResultadoResolucionAccion.Resuelta when final == EstadoSolicitudAccion.Cancelada => "cancelada_por_categoria",
                    ResultadoResolucionAccion.Resuelta => "aprobada",
                    ResultadoResolucionAccion.NoEncontrada => "no_encontrada",
                    ResultadoResolucionAccion.NoEsAprobador => "no_es_aprobador",
                    _ => "estado_invalido",
                }, estado);
            }
        });

        g.MapPost("/{id:long}/rechazar", async (long id, MotivoRechazo? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, ISolicitudFirmaRepositorio firmas, ITipoAccionPersonalRepositorio tipos,
            CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            var motivo = cuerpo?.Motivo?.Trim();

            // Firma activa: rechazar cancela el paquete RUBRICA y deja la accion Rechazada. Puede rechazar cualquier
            // aprobador de la cadena o el admin (bypass; en las salariales no), mientras el paquete siga en proceso; el proponente no (SoD).
            var salarial = (await tipos.ObtenerAsync(inst, det.Solicitud.TipoAccionPersonalId, ct))?.Clase.EsSalarial() == true;
            if (det.Solicitud.Estado == EstadoSolicitudAccion.EnFirma)
            {
                // La visibilidad/SoD va ANTES del motivo: un actor no elegible SIEMPRE recibe 404, sin oraculo por el motivo.
                if (salarial)
                {
                    // Revision final (I-1): en las salariales solo rechaza un firmante de la cadena, nunca la destinataria y sin
                    // bypass de administracion (antes de tocar el paquete de RUBRICA).
                    if (actor.PersonaId is { } yo && yo == det.Solicitud.PersonaId)
                        return Results.Conflict(new { error = "Separaci\u00f3n de deberes: la persona destinataria no rechaza su propia acci\u00f3n." });
                    if (actor.PersonaId is not { } firmante || !det.Cadena.Any(c => c.AprobadorPersonaId == firmante)) return Results.NotFound();
                }
                else if (!VisibleParaResolver(actor, det)) return Results.NotFound();
                if (det.Solicitud.SolicitadoPor == actor.Id)
                    return Results.Conflict(new { error = "Separaci\u00f3n de deberes: el proponente no rechaza su acci\u00f3n; use cancelar." });
                if (string.IsNullOrEmpty(motivo) || motivo.Length > 1000)
                    return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
                var firma = await solicitudes.UltimaFirmaAccionAsync(inst, id, ct);
                if (firma?.CodigoRubrica is { } codigo
                    && http.RequestServices.GetService<IClienteRubrica>() is { } cliente)
                {
                    // El paquete puede estar ya terminal (409) o RUBRICA caida: el rechazo local procede igual.
                    try { await cliente.CancelarAsync(codigo, ct); } catch (ErrorRubricaException) { }
                }
                if (firma is not null) await firmas.MarcarCanceladaAsync(inst, firma.Id, actor.Id, ct);
                return await Finalizar(await solicitudes.RechazarEnFirmaAsync(inst, id, actor.PersonaId, actor.Id, motivo, ct), inst, id, solicitudes, ct);
            }

            // La elegibilidad (404/403/409, incluida SoD) va ANTES del motivo, igual que el flujo viejo (pre-T8).
            // Clases salariales (revision T9, M-1): misma elegibilidad que aprobar (destinataria 409, sin bypass de admin, solo el
            // aprobador del nivel actual). Las demas clases, igual que antes.
            if (Elegibilidad(actor, det, salarial) is { } err) return err;
            if (string.IsNullOrEmpty(motivo) || motivo.Length > 1000)
                return Invalido("motivo", "El motivo es obligatorio (m\u00e1ximo 1000 caracteres).");
            return await Finalizar(await solicitudes.RechazarAsync(inst, id, actor.PersonaId, actor.Id, motivo, ct), inst, id, solicitudes, ct);
        });

        // Aplicar (Inc 14, 12.1): RH re-aplica el nombramiento de una accion FirmadaPendienteAplicar tras resolver el
        // conflicto afuera. Gateo de poblacion como el resto (admin de institucion o la persona destino en su alcance).
        // Exito -> Aprobada; si vuelve a chocar, se mantiene FirmadaPendienteAplicar con el nuevo motivo (409).
        g.MapPost("/{id:long}/aplicar", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudAccionPersonalRepositorio solicitudes, IPersonaRepositorio personas, IAlcancePoblacion alcance, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (await solicitudes.ObtenerAsync(inst, id, ct) is not { } det) return Results.NotFound();
            if (!ActorHelper.EsAdminInstitucion(actor)
                && !await AlcanceHelper.EnAlcanceAsync(actor, inst, det.Solicitud.PersonaId, personas, alcance, ct))
                return Results.NotFound();
            if (det.Solicitud.Estado != EstadoSolicitudAccion.FirmadaPendienteAplicar)
                return Results.Conflict(new { error = "Solo se puede aplicar una acci\u00f3n firmada pendiente de aplicar." });
            return await Finalizar(await solicitudes.ReaplicarNombramientoAsync(inst, id, actor.Id, ct), inst, id, solicitudes, ct);
        });
    }

    /// <summary>
    /// Proponer con firma por la cadena (Inc 14, 7.2). Secuencia (espeja a T6): valida separacion de deberes y la
    /// precondicion de cedula SIN persistir; crea la accion en Solicitada (para tener su id en la referencia); genera la
    /// resolucion; crea el paquete RUBRICA ANTES de pasar a EnFirma (un fallo de RUBRICA deja la accion Solicitada, sin
    /// SolicitudFirma); liga la SolicitudFirma y, recien ahi, transiciona a EnFirma (lo que notifica a la cadena).
    /// </summary>
    private static async Task<IResult> ProponerEnFirma(
        HttpContext http, long inst, Usuario actor, SolicitudAccionPersonal destino, TipoAccionPersonal tipo,
        ISolicitudAccionPersonalRepositorio solicitudes, ISolicitudFirmaRepositorio firmas, IGeneradorResolucionAccionPdf generador,
        RubricaOpciones opc, TimeProvider tiempo, CancellationToken ct)
    {
        // El cliente SALIENTE solo esta registrado si Rubrica:Habilitado=true; se resuelve despues del gate.
        if (http.RequestServices.GetService<IClienteRubrica>() is not { } cliente)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        var datos = await solicitudes.PrepararFirmaAsync(inst, destino.TipoAccionPersonalId, destino.PersonaId, destino.UnidadId, ct);
        if (datos is null) return Results.NotFound();
        if (datos.Firmantes.Count == 0)
            return Results.Conflict(new { error = "El tipo de aprobaci\u00f3n del tipo de acci\u00f3n no tiene pasos." });

        // SoD: el proponente no puede ser firmante de su propia accion (se valida AL PROPONER).
        if (actor.PersonaId is { } apid && datos.Firmantes.Any(f => f.PersonaId == apid))
            return Results.Conflict(new { error = "Separaci\u00f3n de deberes: el proponente no puede firmar su propia acci\u00f3n de personal." });

        // Precondicion de cedula: cada aprobador de la cadena debe tener identificacion (RUBRICA es el gate autoritativo).
        var sinCedula = datos.Firmantes.Where(f => string.IsNullOrWhiteSpace(f.Cedula)).ToList();
        if (sinCedula.Count > 0)
            return Results.UnprocessableEntity(new
            {
                error = "No se puede enviar a firma: hay aprobadores de la cadena sin c\u00e9dula registrada.",
                aprobadoresSinCedula = sinCedula.Select(f => new { f.Orden, f.PersonaId }).ToList(),
            });

        // Crear la accion en Solicitada (snapshot de la cadena) para obtener su id; RUBRICA se llama antes de EnFirma.
        destino.InstitucionId = inst;
        destino.Estado = EstadoSolicitudAccion.Solicitada;
        destino.NivelActual = 1;
        destino.SolicitadoPor = actor.Id;
        destino.FechaCreacion = tiempo.GetUtcNow();
        try
        {
            await solicitudes.CrearAsync(destino, actor.Id, ct);
        }
        catch (InvalidOperationException)
        {
            return Results.Conflict(new { error = "El tipo de aprobaci\u00f3n del tipo de acci\u00f3n no tiene pasos." });
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return Invalido("unidadId", "La unidad no existe en esta instituci\u00f3n.");
        }

        var numeroAccion = string.IsNullOrWhiteSpace(destino.NumeroAccionPersonal)
            ? "AP-" + destino.Id.ToString(CultureInfo.InvariantCulture) : destino.NumeroAccionPersonal!;
        var pdf = generador.Generar(new DatosResolucion(
            datos.InstitucionNombre, numeroAccion, datos.PersonaDestinoNombre, destino.Puesto, destino.Clase,
            datos.UnidadDestinoNombre, tipo.Nombre, destino.FechaEfectiva, destino.VigenciaHastaDestino, destino.Justificacion,
            datos.Firmantes.Select(f => new FirmanteResolucion("Firmante " + f.Orden.ToString(CultureInfo.InvariantCulture), f.Nombre)).ToList()));

        // referenciaExterna = g360-{inst}-accion-{id}-{intento}; idempotencia por (sistema, referencia) en RUBRICA.
        var intento = await firmas.ContarPorEntidadAsync(inst, EntidadFirma, destino.Id, ct) + 1;
        var referencia = string.Create(CultureInfo.InvariantCulture, $"g360-{inst}-accion-{destino.Id}-{intento}");
        var urlRetorno = opc.UrlRetornoBase.TrimEnd('/') + "/" + destino.Id.ToString(CultureInfo.InvariantCulture);
        var cedulas = datos.Firmantes.Select(f => f.Cedula!).ToList();
        var datosPaquete = new DatosPaquete("Resoluci\u00f3n de acci\u00f3n de personal " + numeroAccion, referencia,
            cedulas, urlRetorno, FechaLimite: null, Posicion: null);
        var nombreArchivo = "resolucion-accion-" + destino.Id.ToString(CultureInfo.InvariantCulture) + ".pdf";

        PaqueteCreado paquete;
        try
        {
            paquete = await cliente.CrearPaqueteAsync(pdf, nombreArchivo, datosPaquete, ct);
        }
        catch (ErrorRubricaException ex)
        {
            // Falla EN FIRME: la accion queda Solicitada (NO EnFirma) y sin SolicitudFirma. RUBRICA es el gate del padron.
            var estado = ex.Estado is >= 400 and < 500 ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status502BadGateway;
            return Results.Json(new { error = "R\u00daBRICA rechaz\u00f3 la creaci\u00f3n del paquete de firma.", detalle = ex.Message }, statusCode: estado);
        }

        var firma = new SolicitudFirma
        {
            InstitucionId = inst,
            PersonaId = destino.PersonaId, // el expediente que recibe la resolucion es el del FUNCIONARIO de la accion
            Tipo = TipoFirma.ResolucionAccion,
            ReferenciaExterna = referencia,
            CodigoRubrica = paquete.Codigo,
            Estado = EstadoFirma.Enviada,
            FirmantesJson = JsonSerializer.Serialize(cedulas.Select(c => new { cedula = c }).ToList()),
            EntidadTipo = EntidadFirma,
            EntidadId = destino.Id,
            FechaCreacion = tiempo.GetUtcNow(),
        };
        try
        {
            await firmas.CrearEnviadaAsync(firma, actor.Id, ct);
        }
        catch (DbUpdateException)
        {
            return Results.Conflict(new { error = "La acci\u00f3n ya est\u00e1 en proceso de firma." });
        }

        if (!await solicitudes.MarcarEnFirmaAsync(inst, destino.Id, firma.Id, actor.Id, ct))
        {
            await firmas.MarcarCanceladaAsync(inst, firma.Id, actor.Id, ct);
            return Results.Conflict(new { error = "La acci\u00f3n ya est\u00e1 en proceso de firma." });
        }

        destino.Estado = EstadoSolicitudAccion.EnFirma;
        return Results.Created($"/acciones-personal/{destino.Id}", new
        {
            solicitud = Dto(destino),
            urlFirma = paquete.UrlFirma,
            codigo = paquete.Codigo,
            referencia,
            solicitudFirmaId = firma.Id,
        });
    }

    /// <summary>
    /// Envio con RUBRICA de una accion de escala (Inc 38, §7.4). Nada se persiste hasta tener el paquete: firmantes de los pasos
    /// ya resueltos (sin cedula -> <c>sin_cedula</c>), nombres, montos de su fila viva de <c>planilla.salario_reconocido</c>
    /// (<paramref name="fila"/>, ya verificada por el llamador), resolucion salarial en PDF, paquete RUBRICA (rechazo o red caida ->
    /// <c>rubrica_error</c>, la accion sigue PendienteEnviar), SolicitudFirma y recien ahi <c>EnviarAsync</c> a EnFirma (que avisa a
    /// la cadena). Devuelve null si se envio, o el fallo. Nunca lleva montos en el mensaje ni en el log.
    /// </summary>
    private static async Task<EnvioFallido?> EnviarEnFirmaAsync(
        HttpContext http, long inst, Usuario actor, SolicitudAccionPersonal sol, TipoAccionPersonal tipo, IReadOnlyList<PasoEnvio> pasos,
        FilaSalarial fila, ISolicitudAccionPersonalRepositorio solicitudes, ISolicitudFirmaRepositorio firmas,
        IGeneradorResolucionAccionPdf generador, RubricaOpciones opc, TimeProvider tiempo, ILogger log, CancellationToken ct)
    {
        const string ErrorRubrica = "R\u00daBRICA no pudo crear el paquete de firma; la acci\u00f3n sigue pendiente de enviar.";
        var id = sol.Id;
        if (http.RequestServices.GetService<IClienteRubrica>() is not { } cliente)
            return new EnvioFallido(id, "rubrica_error", ErrorRubrica);

        var firmantes = await solicitudes.FirmantesAsync(inst, pasos, ct);
        if (firmantes.Any(f => string.IsNullOrWhiteSpace(f.Cedula)))
            return new EnvioFallido(id, "sin_cedula", "No se puede enviar a firma: hay aprobadores de la cadena sin c\u00e9dula registrada.");

        if (await solicitudes.PrepararFirmaAsync(inst, tipo.Id, sol.PersonaId, sol.UnidadId, ct) is not { } datos)
            return new EnvioFallido(id, "no_encontrada", "La acci\u00f3n de personal no existe.");

        var numeroAccion = string.IsNullOrWhiteSpace(sol.NumeroAccionPersonal)
            ? "AP-" + id.ToString(CultureInfo.InvariantCulture) : sol.NumeroAccionPersonal!;
        var pdf = generador.GenerarSalarial(new DatosResolucionSalarial(
            datos.InstitucionNombre, numeroAccion, datos.PersonaDestinoNombre, sol.Puesto, sol.Clase, datos.UnidadDestinoNombre,
            tipo.Clase, ResultadoTexto(fila.Resultado), fila.Numero, fila.RigeDesde, EsquemaTexto(fila.EsquemaAnterior),
            EsquemaTexto(fila.EsquemaNuevo), fila.MontoAnterior, fila.MontoNuevo, sol.Justificacion,
            firmantes.Select(f => new FirmanteResolucion("Firmante " + f.Orden.ToString(CultureInfo.InvariantCulture), f.Nombre)).ToList()));

        var intento = await firmas.ContarPorEntidadAsync(inst, EntidadFirma, id, ct) + 1;
        var referencia = string.Create(CultureInfo.InvariantCulture, $"g360-{inst}-accion-{id}-{intento}");
        var urlRetorno = opc.UrlRetornoBase.TrimEnd('/') + "/" + id.ToString(CultureInfo.InvariantCulture);
        var cedulas = firmantes.Select(f => f.Cedula!).ToList();
        var datosPaquete = new DatosPaquete("Resoluci\u00f3n salarial de acci\u00f3n de personal " + numeroAccion, referencia,
            cedulas, urlRetorno, FechaLimite: null, Posicion: null);
        var nombreArchivo = "resolucion-accion-salarial-" + id.ToString(CultureInfo.InvariantCulture) + ".pdf";

        PaqueteCreado paquete;
        try
        {
            paquete = await cliente.CrearPaqueteAsync(pdf, nombreArchivo, datosPaquete, ct);
        }
        catch (Exception ex) when (ex is ErrorRubricaException or HttpRequestException
            || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // RUBRICA rechazo o no respondio (red caida, timeout): esta accion falla y el lote sigue.
            log.LogError("Envio a RUBRICA fallido ({Tipo}) para la accion {Accion} (institucion {Inst}).", ex.GetType().Name, id, inst);
            return new EnvioFallido(id, "rubrica_error", ErrorRubrica);
        }

        // Ya hay paquete: cualquier falla al registrarlo aqui lo cancela en RUBRICA (best effort) antes de informar.
        // Revision final (I-2): desde aqui NO se usa el token de la peticion. Si el cliente corta, el registro (o la cancelacion
        // compensatoria) termina igual: nunca queda un paquete vivo en RUBRICA con la accion PendienteEnviar.
        var sinCorte = CancellationToken.None;
        var firma = new SolicitudFirma
        {
            InstitucionId = inst,
            PersonaId = sol.PersonaId, // el expediente que recibe la resolucion es el de la persona destinataria
            Tipo = TipoFirma.ResolucionAccionSalarial,
            ReferenciaExterna = referencia,
            CodigoRubrica = paquete.Codigo,
            Estado = EstadoFirma.Enviada,
            FirmantesJson = JsonSerializer.Serialize(cedulas.Select(c => new { cedula = c }).ToList()),
            EntidadTipo = EntidadFirma,
            EntidadId = id,
            FechaCreacion = tiempo.GetUtcNow(),
        };
        var creada = false;
        try
        {
            await firmas.CrearEnviadaAsync(firma, actor.Id, sinCorte);
            creada = true;
            if (await solicitudes.EnviarAsync(inst, id, pasos, actor.Id, firma.Id, sinCorte)) return null;
            // Carrera: otro envio la saco de PendienteEnviar.
        }
        catch (Exception ex)
        {
            log.LogError("No se pudo registrar el envio a firma ({Tipo}) de la accion {Accion} (institucion {Inst}).", ex.GetType().Name, id, inst);
            // El contexto puede quedar con la fila fallida trackeada: se limpia para que el resto del lote no la arrastre.
            http.RequestServices.GetRequiredService<Gente360DbContext>().ChangeTracker.Clear();
            await CancelarPaqueteAsync(cliente, firmas, creada ? firma.Id : null, paquete.Codigo, inst, id, actor.Id, log, sinCorte);
            return new EnvioFallido(id, "error_interno", "No se pudo registrar el env\u00edo a firma; la acci\u00f3n sigue pendiente de enviar.");
        }
        await CancelarPaqueteAsync(cliente, firmas, firma.Id, paquete.Codigo, inst, id, actor.Id, log, sinCorte);
        return new EnvioFallido(id, "estado_invalido", "La acci\u00f3n de personal no est\u00e1 pendiente de enviar.");
    }

    /// <summary>
    /// Cancela, de verdad best effort, el paquete en RUBRICA y (si se llego a crear) la SolicitudFirma local. Ninguna falla sale
    /// de aqui salvo la cancelacion real de la peticion; se registra con ids, sin montos ni contenido.
    /// </summary>
    private static async Task CancelarPaqueteAsync(IClienteRubrica cliente, ISolicitudFirmaRepositorio firmas, long? firmaId, string codigo,
        long inst, long accion, long actorId, ILogger log, CancellationToken ct)
    {
        if (firmaId is { } fid)
        {
            try { await firmas.MarcarCanceladaAsync(inst, fid, actorId, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogError("No se pudo marcar cancelada la solicitud de firma {Firma} de la accion {Accion} (institucion {Inst}): {Tipo}.",
                    fid, accion, inst, ex.GetType().Name);
            }
        }
        try { await cliente.CancelarAsync(codigo, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogError("No se pudo cancelar en RUBRICA el paquete {Codigo} de la accion {Accion} (institucion {Inst}): {Tipo}.",
                codigo, accion, inst, ex.GetType().Name);
        }
    }

    /// <summary>Fila viva (no anulada, la mas reciente) de planilla.salario_reconocido de la accion, con el numero de su escala.</summary>
    private sealed record FilaSalarial(int Numero, Dominio.Planillas.Escala.ResultadoAumento Resultado,
        Dominio.Planillas.Insumos.EsquemaSalarial EsquemaAnterior, Dominio.Planillas.Insumos.EsquemaSalarial EsquemaNuevo,
        decimal MontoAnterior, decimal MontoNuevo, DateOnly RigeDesde);

    private static Task<FilaSalarial?> FilaSalarialVivaAsync(HttpContext http, long inst, long accionId, CancellationToken ct)
    {
        var planillas = http.RequestServices.GetRequiredService<PlanillasDbContext>();
        return (
            from r in planillas.SalariosReconocidos.AsNoTracking()
            join e in planillas.EscalasSalariales.AsNoTracking() on r.EscalaId equals e.Id
            where r.InstitucionId == inst && e.InstitucionId == inst && r.AccionId == accionId && r.AnuladoEn == null
            orderby r.Id descending
            select new FilaSalarial(e.Numero, r.Resultado, r.EsquemaAnterior, r.EsquemaNuevo, r.MontoAnterior, r.MontoNuevo, r.RigeDesde))
            .FirstOrDefaultAsync(ct);
    }

    private static string ResultadoTexto(Dominio.Planillas.Escala.ResultadoAumento r) => r switch
    {
        Dominio.Planillas.Escala.ResultadoAumento.Aumento => "Aumento de salario",
        Dominio.Planillas.Escala.ResultadoAumento.AumentoConTraslado => "Aumento con traslado a salario global",
        Dominio.Planillas.Escala.ResultadoAumento.SinCambio => "Sin cambio de salario",
        Dominio.Planillas.Escala.ResultadoAumento.Congelado => "Salario congelado",
        _ => r.ToString(),
    };

    private static string EsquemaTexto(Dominio.Planillas.Insumos.EsquemaSalarial e) => e switch
    {
        Dominio.Planillas.Insumos.EsquemaSalarial.Compuesto => "Salario compuesto",
        Dominio.Planillas.Insumos.EsquemaSalarial.Global => "Salario global",
        _ => e.ToString(),
    };

    /// <summary>Puede ver/resolver quien no revela la existencia a terceros: admin de institucion (bypass) o aprobador de la cadena.</summary>
    private static bool VisibleParaResolver(Usuario actor, SolicitudAccionDetalle det) =>
        ActorHelper.EsAdminInstitucion(actor)
        || (actor.PersonaId is { } pid && det.Cadena.Any(c => c.AprobadorPersonaId == pid));

    /// <summary>
    /// Reconstruye la urlFirma a partir del codigo del paquete (<c>{BaseUrl}/firmar/{codigo}</c>). RUBRICA es la duena de
    /// la URL definitiva; esto asume que el portal se sirve bajo la misma BaseUrl (ver concern del reporte).
    /// </summary>
    private static string? UrlFirma(RubricaOpciones opc, SolicitudFirma? firma) =>
        firma?.CodigoRubrica is { } codigo && !string.IsNullOrWhiteSpace(opc.BaseUrl)
            ? opc.BaseUrl.TrimEnd('/') + "/firmar/" + codigo : null;

    /// <summary>
    /// Elegibilidad para resolver (aprobar/rechazar): admin de institucion (bypass) o aprobador del NIVEL ACTUAL.
    /// Quien no es admin ni esta en la cadena no debe saber que existe (404); quien esta pero no en el nivel actual, 403.
    /// Separacion de deberes: nadie resuelve la accion que propuso (409). Devuelve el error, o null si es elegible.
    /// </summary>
    private static IResult? Elegibilidad(Usuario actor, SolicitudAccionDetalle det, bool salarial = false)
    {
        var s = det.Solicitud;
        if (salarial)
        {
            // Inc 38 (revision T8): en las acciones de escala la destinataria nunca aprueba la suya, y NO hay bypass de
            // administracion: solo aprueba el aprobador del nivel actual.
            if (actor.PersonaId is { } yo && yo == s.PersonaId)
                return Results.Conflict(new { error = "Separaci\u00f3n de deberes: la persona destinataria no aprueba su propia acci\u00f3n." });
            if (actor.PersonaId is not { } pid || !det.Cadena.Any(c => c.AprobadorPersonaId == pid)) return Results.NotFound();
            if (!det.Cadena.Any(c => c.Orden == s.NivelActual && c.AprobadorPersonaId == pid && c.Estado == EstadoPasoAprobacion.Pendiente))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        else if (!ActorHelper.EsAdminInstitucion(actor))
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
            ResultadoResolucionAccion.SustitutoNoInterinoAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la plaza destino tiene al titular ausente y solo admite un nombramiento Interino como sustituci\u00f3n." }),
            ResultadoResolucionAccion.PlazaConSustitutoAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la plaza destino tiene un sustituto vigente sin ausencia que lo respalde; primero se cierra al interino." }),
            ResultadoResolucionAccion.SustitutoTraslapadoAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la plaza destino ya tiene un sustituto vigente en esas fechas." }),
            ResultadoResolucionAccion.SustitutoExcedeAusenciaAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la ausencia del titular ya tiene fecha de reintegro y el sustituto debe terminar a m\u00e1s tardar ese d\u00eda." }),
            ResultadoResolucionAccion.SalarioReconocidoNoEncontradoAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: no tiene un salario reconocido vigente (se anul\u00f3 o no existe)." }),
            ResultadoResolucionAccion.CategoriaCambiadaAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la persona cambi\u00f3 de categor\u00eda salarial y la acci\u00f3n se anul\u00f3." }),
            ResultadoResolucionAccion.TrasladoGlobalConflictoAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: el traslado a salario global choca con los pluses o el perfil de pago de la persona." }),
            ResultadoResolucionAccion.MismaPersonaAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: quien la envi\u00f3 y quien la firm\u00f3 deben ser personas distintas, y ninguno puede ser la persona destinataria." }),
            ResultadoResolucionAccion.TrasladoConCambioCategoriaAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la persona cambi\u00f3 de categor\u00eda despu\u00e9s de la fecha de rige y el traslado a salario global queda pendiente de definici\u00f3n." }),
            ResultadoResolucionAccion.SinVigenteEnRigeAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n: la persona no ten\u00eda nombramiento vigente el d\u00eda en que rige el aumento." }),
            ResultadoResolucionAccion.ErrorInternoAlAplicar => Results.Conflict(new { error =
                "No se pudo aplicar la acci\u00f3n por un error interno; qued\u00f3 pendiente de aplicar." }),
            _ => Results.Conflict(new { error = "La acci\u00f3n de personal no permite esta operaci\u00f3n en su estado actual." }),
        };

    public static SolicitudDto Dto(SolicitudAccionPersonal s) => Dto(s, null);

    /// <summary>DTO de la solicitud; <paramref name="clase"/> es la clase de movimiento de su TIPO (Inc 38). Nunca lleva montos.</summary>
    public static SolicitudDto Dto(SolicitudAccionPersonal s, ClaseMovimiento? clase) => new(
        s.Id, s.PersonaId, s.TipoAccionPersonalId, s.Puesto, s.Clase, s.Especialidad, s.UnidadId, s.Jornada,
        s.Condicion.ToString(), s.FechaEfectiva, s.NumeroAccionPersonal, s.Justificacion, s.Estado.ToString(), s.NivelActual,
        s.SolicitadoPor, s.FechaCreacion, s.FechaResolucion, s.MotivoRechazo, s.NombramientoResultanteId, s.VigenciaHastaDestino, s.PlazaIdDestino,
        clase?.ToString(), s.EscalaNumero);

    /// <summary>
    /// Suplente vigente hoy del delegante para el envio de acciones (Inc 21): alcance Todos, o PorTramite igual a
    /// <c>accion_personal</c> (la especifica gana; luego la de menor id). Null si no hay.
    /// </summary>
    private static async Task<long?> SuplenteAsync(IDelegacionRepositorio delegaciones, long inst, long delegante, DateOnly hoy, CancellationToken ct) =>
        (await delegaciones.VigentesDeDeleganteAsync(inst, delegante, hoy, ct))
            .Where(x => x.InstitucionId == inst && (x.Alcance == AlcanceDelegacion.Todos
                || (x.Alcance == AlcanceDelegacion.PorTramite
                    && string.Equals(x.TipoTramite?.Trim(), TramiteAccion, StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(x => x.Alcance == AlcanceDelegacion.PorTramite).ThenBy(x => x.Id)
            .Select(x => (long?)x.PersonaSuplenteId).FirstOrDefault();

    /// <summary>Bloque de salario de la accion: su fila de planilla.salario_reconocido (la mas reciente) con el numero de su escala.</summary>
    private static async Task<SalarioAccionDto?> SalarioAsync(HttpContext http, long inst, long accionId, CancellationToken ct)
    {
        var planillas = http.RequestServices.GetRequiredService<PlanillasDbContext>();
        var fila = await (
            from r in planillas.SalariosReconocidos.AsNoTracking()
            join e in planillas.EscalasSalariales.AsNoTracking() on r.EscalaId equals e.Id
            where r.InstitucionId == inst && e.InstitucionId == inst && r.AccionId == accionId
            orderby r.Id descending
            select new { e.Numero, r.Resultado, r.EsquemaAnterior, r.EsquemaNuevo, r.MontoAnterior, r.MontoNuevo, r.RigeDesde, r.AplicadoEn })
            .FirstOrDefaultAsync(ct);
        return fila is null ? null : new SalarioAccionDto(fila.Numero, fila.Resultado.ToString(), fila.EsquemaAnterior.ToString(),
            fila.EsquemaNuevo.ToString(), Dinero(fila.MontoAnterior), Dinero(fila.MontoNuevo), fila.RigeDesde, fila.AplicadoEn);
    }

    private static string Dinero(decimal m) => m.ToString("0.00", CultureInfo.InvariantCulture);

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
