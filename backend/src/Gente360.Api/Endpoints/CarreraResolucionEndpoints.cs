using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Firma;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Firma;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Resolucion de solicitudes de carrera profesional (Inc 27, Task 19; spec 5.1 y 10). Requiere <c>carrera.resolver</c>.
/// POST /carrera/solicitudes/{id}/resolver (aprobar; metodo "stepup" por defecto o "firma" RUBRICA, como la aprobacion del Manual de Puestos): re-evalua el estudio EN EL SERVIDOR
/// (no confia en ninguna bandera del cliente) y solo aprueba si no hay bloqueos legales ni pendientes; acepta y PERSISTE los juicios de afinidad y el requisito a mano.
/// Step-up: consolida de inmediato en una transaccion (reconocimiento por atestado con su rige + novedades Alta + saldo). Firma: congela el plan, genera el PDF de la resolucion,
/// crea el paquete en RUBRICA y la solicitud queda EnFirma; el cierre lo hace el callback (CierreResolucionCarrera) con la MISMA consolidacion.
/// POST /carrera/solicitudes/{id}/denegar: motivo obligatorio; informa el plazo de recurso (3 dias habiles, calendario habil de la institucion) y avisa al solicitante.
/// Separacion de funciones (403, tambien para admin): nadie resuelve su propio caso ni el que estudio (ResponsableEstudioId o cualquier usuario que haya calculado el estudio).
/// Fuera de alcance de poblacion o inexistente: 404.
/// Cadena de aprobacion (Inc 27.1): si la solicitud copio pasos, los previos se aprueban o rechazan en orden con POST /carrera/solicitudes/{id}/pasos/aprobar y /pasos/rechazar
/// (persona asignada, sin permiso adicional) y la resolucion corresponde a las personas del ultimo nivel. Denegar no exige los pasos previos: un caso que no procede no se puede aprobar.
/// </summary>
public static class CarreraResolucionEndpoints
{
    public sealed record ResolverDto(string? Metodo, List<CarreraEstudioEndpoints.JuicioDto>? Juicios, CarreraEstudioEndpoints.RequisitoManoDto? RequisitoAMano);
    public sealed record DenegarDto(string? Motivo);
    public sealed record ResueltaDto(long Id, string Estado, int Reconocimientos, decimal Puntos, DateOnly? Rige);
    public sealed record DenegadaDto(long Id, string Estado, DateOnly PlazoRecurso, int DiasHabilesRecurso, string Motivo);

    public const string EntidadStepUp = "solicitud_carrera";
    public const string MetodoFirma = "firma";
    private const int MaxMotivo = 2000;
    private static readonly EstadoSolicitud[] ResolubleDesde = [EstadoSolicitud.Recibida, EstadoSolicitud.EnEstudio];

    public static void MapCarreraResolucion(this IEndpointRouteBuilder app)
    {
        app.MapPost("/carrera/solicitudes/{id:long}/resolver", ResolverAsync).RequireAuthorization();
        app.MapPost("/carrera/solicitudes/{id:long}/denegar", DenegarAsync).RequireAuthorization();
        app.MapPost("/carrera/solicitudes/{id:long}/pasos/aprobar", (long id, PasoDto? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db, IResolucionCarrera resolucion,
            IBitacoraServicio bitacora, CancellationToken ct) => PasoAsync(id, true, cuerpo, http, ctx, db, resolucion, bitacora, ct)).RequireAuthorization();
        app.MapPost("/carrera/solicitudes/{id:long}/pasos/rechazar", (long id, PasoDto? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db, IResolucionCarrera resolucion,
            IBitacoraServicio bitacora, CancellationToken ct) => PasoAsync(id, false, cuerpo, http, ctx, db, resolucion, bitacora, ct)).RequireAuthorization();
    }

    /// <param name="PuntosVistos">Puntos que mostraba la pantalla al aprobar; si el estudio cambio mientras tanto, no se aprueba a ciegas (409).</param>
    public sealed record PasoDto(string? Motivo, decimal? PuntosVistos);
    public sealed record PasoResueltoDto(long Id, int Orden, string Resultado, bool ListaParaResolver);

    private static async Task<IResult> PasoAsync(long id, bool aprobar, PasoDto? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db, IResolucionCarrera resolucion,
        IBitacoraServicio bitacora, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var sol = await db.Solicitudes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.InstitucionId == inst, ct);
        var cadena = await CadenaCarrera.LeerAsync(db, inst, id, ct);
        // Solo quien figura en la cadena sabe que la solicitud existe.
        if (sol is null || actor.PersonaId is not { } yo || !cadena.Pasos.Any(p => p.AprobadorPersonaId == yo)) return Results.NotFound();
        if (await ImpedimentoAsync(db, inst, sol, actor, "aprueba", ct) is { } impedimento) return impedimento;
        if (sol.Estado != EstadoSolicitud.EnEstudio)
            return Results.Conflict(new { error = $"Los pasos se aprueban con la solicitud en estudio; est\u00e1 {sol.Estado}." });
        if (!cadena.TocaAprobar(yo)) return NoLeToca();

        var motivo = cuerpo?.Motivo?.Trim();
        if (!aprobar && (string.IsNullOrEmpty(motivo) || motivo.Length > MaxMotivo))
            return CatalogosEndpoints.Invalido("motivo", $"El motivo del rechazo es obligatorio (m\u00e1ximo {MaxMotivo} caracteres).");
        decimal? puntos = null;
        if (aprobar)
        {
            var prep = await resolucion.PrepararAsync(sol, null, null, ct);
            if (prep.Plan is null) return NoAprobable(prep);
            puntos = prep.Plan.Lineas.Sum(l => l.Puntos);
            if (cuerpo?.PuntosVistos is { } vistos && vistos != puntos)
                return Results.Conflict(new { error = "El estudio cambi\u00f3 mientras lo revisaba. Vuelva a abrir la solicitud antes de aprobar." });
        }
        var (r, orden) = await CadenaCarrera.ResolverPasoAsync(db, inst, id, yo, actor.Id, aprobar ? null : motivo, ct);
        if (r == ResultadoPasoCarrera.EstadoInvalido) return Results.Conflict(new { error = "La solicitud cambi\u00f3 de estado por otra petici\u00f3n; reintente." });
        if (r == ResultadoPasoCarrera.NoLeCorresponde) return NoLeToca();

        var idTexto = id.ToString(CultureInfo.InvariantCulture);
        // ValorAnterior del rechazo alimenta la plantilla del aviso al analista.
        await bitacora.Registrar(aprobar ? "carrera_paso_aprobado" : "carrera_paso_rechazado", "solicitud_carrera", idTexto, aprobar ? null : motivo,
            aprobar ? $"nivel={orden};puntos={puntos!.Value.ToString("0.##", CultureInfo.InvariantCulture)}" : $"nivel={orden}", ct);
        var despues = await CadenaCarrera.LeerAsync(db, inst, id, ct);
        if (aprobar) await bitacora.Registrar("carrera_paso_por_aprobar", "solicitud_carrera", idTexto, null, $"nivel={despues.NivelActual}", ct);
        return Results.Ok(new PasoResueltoDto(id, orden, aprobar ? "Aprobado" : "Rechazado", despues.ListaParaResolver));
    }

    private static IResult NoLeToca() => Results.Conflict(new { error = "Este paso no le corresponde en este momento: ya se resolvi\u00f3 o falta uno anterior." });

    private static IResult NoAprobable(PreparacionResolucion prep) => prep.Error is not null
        ? Results.UnprocessableEntity(new { error = prep.Error })
        : Results.Conflict(new { error = "La solicitud no se puede aprobar: hay requisitos legales incumplidos o pendientes de revisar.", bloqueos = prep.Bloqueos, pendientes = prep.Pendientes });

    /// <summary>Separacion de funciones (403, sin excepcion de admin): ni el solicitante ni quien estudio el caso lo aprueban o resuelven.</summary>
    private static async Task<IResult?> ImpedimentoAsync(Gente360DbContext db, long inst, SolicitudCarrera sol, Usuario actor, string verbo, CancellationToken ct)
    {
        if (actor.PersonaId is { } p && p == sol.PersonaId)
            return Results.Json(new { error = $"Separaci\u00f3n de funciones: nadie {verbo} su propia solicitud." }, statusCode: StatusCodes.Status403Forbidden);
        var idTexto = sol.Id.ToString(CultureInfo.InvariantCulture);
        if (sol.ResponsableEstudioId == actor.Id
            || await db.Bitacora.AsNoTracking().AnyAsync(b => b.InstitucionId == inst && b.Accion == "carrera_estudio_calculado" && b.Entidad == "solicitud_carrera"
                                                              && b.EntidadId == idTexto && b.UsuarioId == actor.Id, ct))
            return Results.Json(new { error = $"Separaci\u00f3n de funciones: quien estudi\u00f3 la solicitud no la {verbo}." }, statusCode: StatusCodes.Status403Forbidden);
        return null;
    }

    internal sealed record Contexto(long Inst, Usuario Actor, SolicitudCarrera Sol);

    /// <summary>Permiso, existencia, separacion de funciones y alcance; devuelve el contexto o la respuesta de error.</summary>
    internal static async Task<(Contexto? Ctx, IResult? Error)> AutorizarAsync(long id, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, Gente360DbContext db, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
            || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, CarreraConfiguracionEndpoints.Recurso, "resolver"))
            return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        var sol = await db.Solicitudes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.InstitucionId == inst, ct);
        if (sol is null) return (null, Results.NotFound());

        // Separacion de funciones (hard 403, sin excepcion de admin): antes del alcance, porque solo afecta a quien ya conoce el caso (es el solicitante o lo estudio).
        if (await ImpedimentoAsync(db, inst, sol, actor, "resuelve", ct) is { } impedimento) return (null, impedimento);

        var visible = await alcance.ResolverAsync(actor, inst, ct);
        var asignada = actor.PersonaId is { } yo && await db.AprobacionesCarrera.AsNoTracking().AnyAsync(a => a.InstitucionId == inst && a.SolicitudId == id && a.AprobadorPersonaId == yo, ct);
        if (!asignada && !visible.EsTotal)
        {
            var unidad = await db.Personas.AsNoTracking().Where(x => x.Id == sol.PersonaId && x.InstitucionId == inst).Select(x => x.UnidadId).FirstOrDefaultAsync(ct);
            if (!visible.Permite(unidad)) return (null, Results.NotFound()); // fuera de alcance: no revela existencia
        }
        return (new Contexto(inst, actor, sol), null);
    }

    private static IResult NoEsDelUltimoNivel() =>
        Results.Json(new { error = "La resoluci\u00f3n corresponde a la persona del \u00faltimo paso de la cadena de aprobaci\u00f3n." }, statusCode: StatusCodes.Status403Forbidden);

    internal static IResult EstadoNoResoluble(EstadoSolicitud e) =>
        Results.Conflict(new { error = $"Solo se puede resolver una solicitud Recibida o En estudio; la solicitud est\u00e1 {e}." });

    private static async Task<IResult> ResolverAsync(long id, ResolverDto? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, Gente360DbContext db,
        IResolucionCarrera resolucion, IVerificadorStepUp stepUp, IOptions<RubricaOpciones> rubricaOpc, ISolicitudFirmaRepositorio firmas, IGeneradorResolucionCarreraPdf generador,
        IAlmacenDocumentoFirmado almacen, IReloj reloj, TimeProvider tiempo, CancellationToken ct)
    {
        var (c, error) = await AutorizarAsync(id, http, ctx, alcance, db, ct);
        if (error is not null) return error;
        var (inst, actor, sol) = (c!.Inst, c.Actor, c.Sol);

        var metodo = cuerpo?.Metodo?.Trim();
        var porFirma = string.Equals(metodo, MetodoFirma, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(metodo) && !porFirma && !string.Equals(metodo, "stepup", StringComparison.OrdinalIgnoreCase))
            return CatalogosEndpoints.Invalido("metodo", "El m\u00e9todo de aprobaci\u00f3n debe ser 'stepup' o 'firma'.");

        if (sol.Estado == EstadoSolicitud.EnFirma)
        {
            var firma = await db.SolicitudesFirma.AsNoTracking().Where(x => x.InstitucionId == inst && x.EntidadTipo == EntidadStepUp && x.EntidadId == id)
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            return Results.Conflict(new { error = "Esta solicitud se firma digitalmente en R\u00daBRICA; el aprobar por clic no aplica.", urlFirma = UrlFirma(rubricaOpc.Value, firma) });
        }
        if (!ResolubleDesde.Contains(sol.Estado)) return EstadoNoResoluble(sol.Estado);

        // Compuerta del servidor: se re-evalua el estudio con lo enviado + lo persistido; sin bloqueos ni pendientes.
        var juicios = cuerpo?.Juicios?.Select(j => new JuicioEntrada(j.Tipo, j.Id, j.Afin, j.Fundamento)).ToList();
        var aMano = cuerpo?.RequisitoAMano is { } m ? new RequisitoManoEntrada(m.GradoRequerido, m.Capacitaciones, m.Fuente) : null;

        var cadena = await CadenaCarrera.LeerAsync(db, inst, id, ct);
        if (!cadena.PuedeResolver(actor.PersonaId)) return NoEsDelUltimoNivel();
        if (!cadena.ListaParaResolver)
            return Results.Conflict(new { error = cadena.Rechazada ? "Un paso de aprobaci\u00f3n fue rechazado: la persona analista debe revisar el estudio." : "Faltan pasos de aprobaci\u00f3n previos a la resoluci\u00f3n." });
        // Lo que ya aprobaron los pasos previos no se cambia al resolver: exige volver al estudio (que reinicia los pasos).
        if (cadena.Pasos.Any(p => p.Orden != cadena.UltimoNivel) && (juicios is { Count: > 0 } || aMano is not null))
            return Results.Conflict(new { error = "La solicitud ya tiene pasos aprobados; para cambiar una valoraci\u00f3n o el requisito del puesto se debe volver a calcular el estudio." });
        var prep = await resolucion.PrepararAsync(sol, juicios, aMano, ct);
        if (prep.Plan is null) return NoAprobable(prep);
        var plan = prep.Plan;

        // Verificacion de la rama elegida ANTES de escribir nada (una clave invalida no debe dejar juicios ni plan guardados).
        if (porFirma)
        {
            if (!rubricaOpc.Value.Habilitado || http.RequestServices.GetService<IClienteRubrica>() is null)
                return CatalogosEndpoints.Invalido("metodo", "La firma digital no est\u00e1 habilitada para esta instituci\u00f3n; use la confirmaci\u00f3n con clave.");
            if (actor.PersonaId is null)
                return Results.UnprocessableEntity(new { error = "No se puede enviar a firma: el resolutor no est\u00e1 ligado a una persona del expediente." });
        }
        else if (await stepUp.VerificarAsync(http, actor, inst, EntidadStepUp, id, ct) is { } errStepUp) return errStepUp;

        await resolucion.GuardarJuiciosAsync(sol, actor.Id, juicios, aMano, ct);
        await resolucion.GuardarPlanAsync(plan, ct);

        if (porFirma)
            return await IniciarFirmaAsync(http, db, inst, actor, sol, plan, rubricaOpc.Value, firmas, generador, resolucion, reloj, tiempo, ct);

        var r = await resolucion.ConsolidarAsync(inst, id, ResolubleDesde, actor.Id, null, null, "stepup", ct);
        switch (r.Resultado)
        {
            case ResultadoConsolidacion.Resuelta:
                await ArchivarResolucionAsync(db, inst, actor, sol, plan, generador, almacen, resolucion, reloj, ct);
                return Results.Ok(new ResueltaDto(id, EstadoSolicitud.Resuelta.ToString(), r.Reconocimientos, r.Puntos, r.Rige));
            case ResultadoConsolidacion.NoExiste: return Results.NotFound();
            case ResultadoConsolidacion.Conflicto:
                return Results.Conflict(new { error = "No se pudo aplicar la resoluci\u00f3n: alg\u00fan atestado ya fue reconocido por otra petici\u00f3n. No se guard\u00f3 ning\u00fan cambio; reintente." });
            default:
                return Results.Conflict(new { error = "La solicitud ya fue resuelta por otra petici\u00f3n; reintente." });
        }
    }

    private static async Task<IResult> DenegarAsync(long id, DenegarDto? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, Gente360DbContext db,
        Gente360.Dominio.Vacaciones.IFeriadoRepositorio feriados, IReloj reloj, IBitacoraServicio bitacora, CancellationToken ct)
    {
        var (c, error) = await AutorizarAsync(id, http, ctx, alcance, db, ct);
        if (error is not null) return error;
        var (inst, actor, sol) = (c!.Inst, c.Actor, c.Sol);

        var motivo = cuerpo?.Motivo?.Trim();
        if (string.IsNullOrEmpty(motivo) || motivo.Length > MaxMotivo)
            return CatalogosEndpoints.Invalido("motivo", $"El motivo de la denegaci\u00f3n es obligatorio (m\u00e1ximo {MaxMotivo} caracteres).");
        if (!ResolubleDesde.Contains(sol.Estado)) return EstadoNoResoluble(sol.Estado);
        if (!(await CadenaCarrera.LeerAsync(db, inst, id, ct)).PuedeResolver(actor.PersonaId)) return NoEsDelUltimoNivel();

        var hoy = reloj.HoyCR();
        var plazo = CalculadoraFechasCarrera.PlazoRecurso(hoy, CalculadoraFechasCarrera.DiasHabilesRecurso, await feriados.FechasActivasAsync(inst, hoy.Year, hoy.Year + 1, ct));
        var ahora = DateTimeOffset.UtcNow;
        var filas = await db.Solicitudes.Where(s => s.Id == id && s.InstitucionId == inst && (s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnEstudio))
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Estado, EstadoSolicitud.Denegada).SetProperty(s => s.MotivoDenegacion, motivo).SetProperty(s => s.PlazoRecurso, plazo)
                .SetProperty(s => s.ResolutorId, actor.Id).SetProperty(s => s.FechaResolucion, ahora), ct);
        if (filas != 1) return Results.Conflict(new { error = "La solicitud cambi\u00f3 de estado por otra petici\u00f3n; reintente." });
        // ValorAnterior alimenta la plantilla del aviso (GeneradorEventos): "plazo=yyyy-MM-dd|motivo".
        await bitacora.Registrar("carrera_solicitud_denegada", "solicitud_carrera", id.ToString(CultureInfo.InvariantCulture),
            $"plazo={plazo:yyyy-MM-dd}|{motivo}", $"{sol.Estado}->Denegada", ct);
        return Results.Ok(new DenegadaDto(id, EstadoSolicitud.Denegada.ToString(), plazo, CalculadoraFechasCarrera.DiasHabilesRecurso, motivo));
    }

    /// <summary>
    /// Rama RUBRICA: el plan ya esta congelado; genera el PDF de la resolucion, crea el paquete (el resolutor es el firmante) ANTES de pasar a EnFirma (un fallo de RUBRICA
    /// deja la solicitud como estaba y sin SolicitudFirma), liga la SolicitudFirma polimorfica y recien ahi transiciona a EnFirma. No consolida nada hasta el callback.
    /// El PDF firmado se archiva en el expediente del BENEFICIARIO (SolicitudFirma.PersonaId).
    /// </summary>
    private static async Task<IResult> IniciarFirmaAsync(HttpContext http, Gente360DbContext db, long inst, Usuario actor, SolicitudCarrera sol, PlanResolucion plan, RubricaOpciones opc,
        ISolicitudFirmaRepositorio firmas, IGeneradorResolucionCarreraPdf generador, IResolucionCarrera resolucion, IReloj reloj, TimeProvider tiempo, CancellationToken ct)
    {
        var cliente = http.RequestServices.GetRequiredService<IClienteRubrica>();
        var resolutor = await db.Personas.AsNoTracking().Where(p => p.Id == actor.PersonaId)
            .Select(p => new { p.NumeroIdentificacion, p.Nombre, p.PrimerApellido, p.SegundoApellido }).FirstOrDefaultAsync(ct);
        if (resolutor is null || string.IsNullOrWhiteSpace(resolutor.NumeroIdentificacion))
            return Results.UnprocessableEntity(new { error = "No se puede enviar a firma: el resolutor no tiene c\u00e9dula registrada." });

        var nombreResolutor = string.Join(' ', new[] { resolutor.Nombre, resolutor.PrimerApellido, resolutor.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var pdf = generador.Generar(await ArmarDatosPdfAsync(db, inst, sol, plan, nombreResolutor, reloj, ct));
        var numero = CarreraSolicitudesEndpoints.Numero(sol.Id);

        // referenciaExterna = g360-{inst}-carrera-{id}-{intento}; idempotencia por (sistema, referencia) en RUBRICA.
        var intento = await firmas.ContarPorEntidadAsync(inst, EntidadStepUp, sol.Id, ct) + 1;
        var referencia = string.Create(CultureInfo.InvariantCulture, $"g360-{inst}-carrera-{sol.Id}-{intento}");
        var urlRetorno = opc.UrlRetornoBase.TrimEnd('/') + "/" + sol.Id.ToString(CultureInfo.InvariantCulture);
        var cedulas = new List<string> { resolutor.NumeroIdentificacion.Trim() };
        var datosPaquete = new DatosPaquete($"Resoluci\u00f3n de carrera profesional {numero}", referencia, cedulas, urlRetorno, FechaLimite: null, Posicion: null);

        PaqueteCreado paquete;
        try
        {
            paquete = await cliente.CrearPaqueteAsync(pdf, $"resolucion-carrera-{numero}.pdf", datosPaquete, ct);
        }
        catch (ErrorRubricaException ex)
        {
            var estado = ex.Estado is >= 400 and < 500 ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status502BadGateway;
            return Results.Json(new { error = "R\u00daBRICA rechaz\u00f3 la creaci\u00f3n del paquete de firma.", detalle = "No se pudo iniciar la firma digital." }, statusCode: estado);
        }

        var firma = new SolicitudFirma
        {
            InstitucionId = inst, PersonaId = sol.PersonaId, Tipo = TipoFirma.ResolucionCarrera, ReferenciaExterna = referencia,
            CodigoRubrica = paquete.Codigo, Estado = EstadoFirma.Enviada,
            FirmantesJson = JsonSerializer.Serialize(cedulas.Select(x => new { cedula = x }).ToList()),
            EntidadTipo = EntidadStepUp, EntidadId = sol.Id, FechaCreacion = tiempo.GetUtcNow(),
        };
        try { await firmas.CrearEnviadaAsync(firma, actor.Id, ct); }
        catch (DbUpdateException) { return Results.Conflict(new { error = "La solicitud ya est\u00e1 en proceso de firma." }); }

        // Reclamo atomico Recibida/EnEstudio -> EnFirma; ResolutorId guarda quien inicio la firma (el cierre lo usa como resolutor).
        var filas = await db.Solicitudes.Where(s => s.Id == sol.Id && s.InstitucionId == inst && (s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnEstudio))
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Estado, EstadoSolicitud.EnFirma).SetProperty(s => s.ResolutorId, actor.Id).SetProperty(s => s.FirmaId, firma.Id)
                .SetProperty(s => s.MetodoResolucion, MetodoFirma), ct);
        if (filas != 1)
        {
            await firmas.MarcarCanceladaAsync(inst, firma.Id, actor.Id, ct);
            try { await cliente.CancelarAsync(paquete.Codigo, ct); } catch (ErrorRubricaException) { }
            return Results.Conflict(new { error = "La solicitud ya fue resuelta por otra petici\u00f3n; reintente." });
        }
        return Results.Ok(new { id = sol.Id, estado = EstadoSolicitud.EnFirma.ToString(), urlFirma = paquete.UrlFirma, codigo = paquete.Codigo, referencia, solicitudFirmaId = firma.Id });
    }

    /// <summary>Archiva la resolucion (rama step-up) en el expediente del beneficiario y la liga a la solicitud. Mejor esfuerzo: la consolidacion ya se confirmo y no se revierte por esto.</summary>
    private static async Task ArchivarResolucionAsync(Gente360DbContext db, long inst, Usuario actor, SolicitudCarrera sol, PlanResolucion plan, IGeneradorResolucionCarreraPdf generador,
        IAlmacenDocumentoFirmado almacen, IResolucionCarrera resolucion, IReloj reloj, CancellationToken ct)
    {
        try
        {
            var nombre = await db.Personas.AsNoTracking().Where(p => p.Id == actor.PersonaId).Select(p => p.Nombre + " " + p.PrimerApellido).FirstOrDefaultAsync(ct) ?? actor.Nombre;
            var pdf = generador.Generar(await ArmarDatosPdfAsync(db, inst, sol, plan, nombre, reloj, ct));
            var huella = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(pdf));
            var docId = await almacen.GuardarAsync(inst, TipoFirma.ResolucionCarrera, sol.PersonaId, $"resolucion-carrera-{CarreraSolicitudesEndpoints.Numero(sol.Id)}.pdf", pdf, huella, ct);
            await db.Solicitudes.Where(s => s.Id == sol.Id && s.InstitucionId == inst && s.DocumentoResolucionId == null)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.DocumentoResolucionId, docId), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            await RegistrarSinArchivarAsync(db, inst, sol.Id, ex);
        }
    }

    private static Task RegistrarSinArchivarAsync(Gente360DbContext db, long inst, long solicitudId, Exception ex)
    {
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst, Accion = "carrera_resolucion_sin_archivar", Entidad = "solicitud_carrera", EntidadId = solicitudId.ToString(CultureInfo.InvariantCulture),
            ValorNuevo = "motivo=" + ex.GetType().Name, Fecha = DateTimeOffset.UtcNow,
        });
        return db.SaveChangesAsync();
    }

    private static async Task<ResolucionCarreraPdfDatos> ArmarDatosPdfAsync(Gente360DbContext db, long inst, SolicitudCarrera sol, PlanResolucion plan, string resolutor, IReloj reloj, CancellationToken ct)
    {
        var institucion = await db.Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.Nombre).FirstOrDefaultAsync(ct) ?? "";
        var p = await db.Personas.AsNoTracking().Where(x => x.Id == sol.PersonaId && x.InstitucionId == inst)
            .Select(x => new { x.Nombre, x.PrimerApellido, x.SegundoApellido, x.NumeroIdentificacion }).FirstAsync(ct);
        var nombre = string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var recibo = DateOnly.FromDateTime(sol.FechaRecibo.ToOffset(TimeSpan.FromHours(-6)).DateTime);
        return new ResolucionCarreraPdfDatos(CarreraSolicitudesEndpoints.Numero(sol.Id), institucion, nombre, p.NumeroIdentificacion, sol.Tipo.ToString(), recibo,
            plan.ValorPunto, plan.Proporcion, resolutor, reloj.HoyCR(),
            plan.Lineas.Select(l => new LineaResolucionPdf(l.Nombre, l.Puntos, l.Norma, l.Rige, l.UltimoDiaPago)).ToList());
    }

    /// <summary>Reconstruye la urlFirma a partir del codigo del paquete (<c>{BaseUrl}/firmar/{codigo}</c>), igual que el Manual de Puestos.</summary>
    private static string? UrlFirma(RubricaOpciones opc, SolicitudFirma? firma) =>
        firma?.CodigoRubrica is { } codigo && !string.IsNullOrWhiteSpace(opc.BaseUrl) ? opc.BaseUrl.TrimEnd('/') + "/firmar/" + codigo : null;
}
