using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Estudio y validacion de requisitos de una solicitud de carrera (Inc 27, Task 16; HU-CAR-07/09/11).
/// GET /carrera/solicitudes/{id}/estudio: semaforo Cumple/NoCumple/PorRevisar por requisito (esquema salarial, puesto, jornada, evaluacion y, por atestado,
/// titulo requisito, financiamiento, fecha del curso, reconocimiento unico y afinidad), el origen del requisito del puesto y la experiencia con 0 puntos y su norma.
/// POST /carrera/solicitudes/{id}/estudio/calcular: mismo semaforo con los juicios de afinidad (fundamento obligatorio) y el requisito a mano que envia el analista (T19: se PERSISTEN, la solicitud pasa a EnEstudio y queda ResponsableEstudioId = quien estudio),
/// mas el calculo de puntos (cursos por modalidad con saldo, grados) y el control de salario global. Los puntos no se persisten: resolver (CarreraResolucionEndpoints) los re-calcula en el servidor.
/// POST /carrera/solicitudes/{id}/devolver (HU-CAR-14): pasa la solicitud a Devuelta con el detalle (obligatorio) y un plazo en dias para responder (si no se indica, el de la institucion: ParametrosCarrera.PlazoDevolucionDias),
/// y avisa al solicitante por app y correo (bitacora carrera_solicitud_devuelta -> GeneradorEventos). Sin detalle: 400 sin cambio de estado ni aviso.
/// POST /carrera/solicitudes/{id}/reenviar: lo ejecuta el propio solicitante; vuelve a Recibida. Dentro del plazo conserva la FechaRecibo original si
/// ParametrosCarrera.ConservarReciboEnDevolucion lo permite; fuera de plazo o si la config no lo permite, el recibo se reinicia a la fecha del reenvio.
/// Estudio y devolver exigen carrera.gestionar y alcance de poblacion sobre la persona de la solicitud (fuera de alcance o inexistente = 404).
/// </summary>
public static class CarreraEstudioEndpoints
{
    public sealed record JuicioDto(string Tipo, long Id, bool? Afin, string? Fundamento);
    public sealed record RequisitoManoDto(string? GradoRequerido, List<string>? Capacitaciones, string? Fuente);
    public sealed record DevolverDto(string? Motivo, int? PlazoDias);
    public sealed record DevueltaDto(long Id, string Estado, DateOnly Plazo);
    public sealed record ReenviadaDto(long Id, string Estado, DateTimeOffset FechaRecibo, bool ReciboConservado);
    private const int MaxPlazoDias = ParametrosCarrera.PlazoDevolucionMaximo;
    private const int MaxMotivo = 2000;
    private static readonly TimeSpan OffsetCR = TimeSpan.FromHours(-6);

    public sealed record CalcularDto(List<JuicioDto>? Juicios, RequisitoManoDto? RequisitoAMano);

    public sealed record ItemDto(string Codigo, string Etiqueta, string Resultado, bool Legal, string Detalle, string? AtestadoTipo, long? AtestadoId);
    public sealed record ExperienciaDto(decimal Puntos, string Norma);
    public sealed record LineaDto(string AtestadoTipo, long AtestadoId, string Nombre, decimal Puntos, decimal HorasSobrantes, string? Causa);
    public sealed record GlobalDto(string Decision, string Motivo, bool RequiereActualizarReferencia, decimal? Compuesto, decimal? Global, decimal? Excedente);
    public sealed record CalculoDto(IReadOnlyList<LineaDto> Lineas, decimal PuntosNuevos, decimal ValorPunto, decimal MontoReferencia, GlobalDto Global);
    public sealed record PasoCadenaDto(int Orden, string Aprobador, string Estado, DateTimeOffset? Fecha, string? Motivo, bool EsResolucion);
    /// <param name="MeCorresponde">A quien consulta le toca aprobar un paso previo a la resolucion.</param>
    /// <param name="ListaParaResolver">Los pasos previos ya aprobaron.</param>
    /// <param name="PuedoResolver">Quien consulta es de las personas del ultimo nivel (o no hay cadena); ademas necesita carrera.resolver.</param>
    public sealed record CadenaDto(IReadOnlyList<PasoCadenaDto> Pasos, bool MeCorresponde, bool ListaParaResolver, bool PuedoResolver);
    public sealed record EstudioDto(long SolicitudId, string Numero, long PersonaId, string Estado, string OrigenRequisitos, bool PuedeAprobar,
        IReadOnlyList<string> Bloqueos, IReadOnlyList<string> Pendientes, IReadOnlyList<ItemDto> Items, ExperienciaDto Experiencia, CalculoDto? Calculo, int PlazoDevolucionDias, CadenaDto? Cadena);

    public static void MapCarreraEstudio(this IEndpointRouteBuilder app)
    {
        app.MapGet("/carrera/solicitudes/{id:long}/estudio", (long id, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, Gente360DbContext db,
            IEstudioCarrera estudio, CancellationToken ct) => EstudiarAsync(id, false, null, http, ctx, alcance, db, estudio, null, null, ct)).RequireAuthorization();

        app.MapPost("/carrera/solicitudes/{id:long}/estudio/calcular", (long id, CalcularDto? dto, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance,
            Gente360DbContext db, IEstudioCarrera estudio, IResolucionCarrera resolucion, IBitacoraServicio bitacora, CancellationToken ct) =>
            EstudiarAsync(id, true, dto, http, ctx, alcance, db, estudio, resolucion, bitacora, ct)).RequireAuthorization();

        app.MapPost("/carrera/solicitudes/{id:long}/devolver", (long id, DevolverDto? dto, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance,
            Gente360DbContext db, IReloj reloj, IBitacoraServicio bitacora, CancellationToken ct) => DevolverAsync(id, dto, http, ctx, alcance, db, reloj, bitacora, ct)).RequireAuthorization();

        app.MapPost("/carrera/solicitudes/{id:long}/reenviar", (long id, HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db, IReloj reloj,
            IBitacoraServicio bitacora, CancellationToken ct) => ReenviarAsync(id, http, ctx, db, reloj, bitacora, ct)).RequireAuthorization();
    }

    private static async Task<IResult> EstudiarAsync(long id, bool calcular, CalcularDto? dto, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance,
        Gente360DbContext db, IEstudioCarrera estudio, IResolucionCarrera? resolucion, IBitacoraServicio? bitacora, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var cadena = await CadenaCarrera.LeerAsync(db, inst, id, ct);
        // Quien aprueba un paso de ESTA solicitud la consulta aunque no gestione carrera ni tenga a la persona en su alcance; calcular sigue exigiendo carrera.gestionar.
        var esAprobador = !calcular && actor.PersonaId is { } yo && cadena.Pasos.Any(p => p.AprobadorPersonaId == yo && p.Estado != EstadoPasoAprobacion.Omitido);
        var autorizacion = http.RequestServices.GetRequiredService<IAutorizacion>();
        if (!esAprobador && !(calcular ? autorizacion.Puede(actor, CarreraConfiguracionEndpoints.Recurso, "gestionar") : autorizacion.PuedeConsultar(actor)))
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        var sol = await db.Solicitudes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.InstitucionId == inst, ct);
        if (sol is null) return Results.NotFound();
        var visible = await alcance.ResolverAsync(actor, inst, ct);
        if (!esAprobador && !visible.EsTotal)
        {
            var unidad = await db.Personas.AsNoTracking().Where(p => p.Id == sol.PersonaId && p.InstitucionId == inst).Select(p => p.UnidadId).FirstOrDefaultAsync(ct);
            if (!visible.Permite(unidad)) return Results.NotFound(); // fuera de alcance: no revela existencia
        }

        var juicios = dto?.Juicios?.Select(j => new JuicioEntrada(j.Tipo, j.Id, j.Afin, j.Fundamento)).ToList();
        var aMano = dto?.RequisitoAMano is { } m ? new RequisitoManoEntrada(m.GradoRequerido, m.Capacitaciones, m.Fuente) : null;
        // Ya estudiada, la consulta tambien trae los puntos y el monto: quien aprueba o resuelve debe ver lo que decide (no guarda nada).
        var r = await estudio.EstudiarAsync(sol, calcular || sol.Estado == EstadoSolicitud.EnEstudio, juicios, aMano, ct);
        if (calcular && resolucion is not null)
        {
            // T19: el estudio deja constancia de quien lo hizo (separacion de funciones al resolver) y recuerda los juicios de afinidad y el requisito a mano.
            await resolucion.GuardarJuiciosAsync(sol, actor.Id, juicios, aMano, ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var filas = await db.Solicitudes.Where(s => s.Id == id && s.InstitucionId == inst && (s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnEstudio))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Estado, EstadoSolicitud.EnEstudio).SetProperty(s => s.ResponsableEstudioId, actor.Id), ct);
            if (filas == 1 && cadena.Existe) await CadenaCarrera.ReiniciarAsync(db, inst, id, ct); // el estudio cambio: lo aprobado ya no vale
            await tx.CommitAsync(ct);
            cadena = await CadenaCarrera.LeerAsync(db, inst, id, ct);
        }
        if (calcular && bitacora is not null)
        {
            await bitacora.Registrar("carrera_estudio_calculado", "solicitud_carrera", sol.Id.ToString(), null,
                $"puntos={r.Calculo?.PuntosNuevos};aprobable={r.Semaforo.PuedeAprobar}", ct);
            if (r.Semaforo.PuedeAprobar && cadena.NivelActual is not null)
                await bitacora.Registrar("carrera_paso_por_aprobar", "solicitud_carrera", sol.Id.ToString(), null, $"nivel={cadena.NivelActual}", ct); // avisa a quien sigue
        }
        var plazo = await PlazoDevolucionAsync(db, inst, ct);
        return Results.Ok(Mapear(r, plazo, await MapearCadenaAsync(db, inst, cadena, sol, actor, ct)));
    }

    private static async Task<IResult> DevolverAsync(long id, DevolverDto? dto, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance,
        Gente360DbContext db, IReloj reloj, IBitacoraServicio bitacora, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
            || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, CarreraConfiguracionEndpoints.Recurso, "gestionar"))
            return Results.StatusCode(StatusCodes.Status403Forbidden);

        var sol = await db.Solicitudes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.InstitucionId == inst, ct);
        if (sol is null) return Results.NotFound();
        var visible = await alcance.ResolverAsync(actor, inst, ct);
        if (!visible.EsTotal)
        {
            var unidad = await db.Personas.AsNoTracking().Where(p => p.Id == sol.PersonaId && p.InstitucionId == inst).Select(p => p.UnidadId).FirstOrDefaultAsync(ct);
            if (!visible.Permite(unidad)) return Results.NotFound();
        }

        // Validaciones ANTES de cualquier cambio de estado o aviso.
        var motivo = dto?.Motivo?.Trim();
        if (string.IsNullOrEmpty(motivo) || motivo.Length > MaxMotivo)
            return CatalogosEndpoints.Invalido("motivo", $"El detalle de la devoluci\u00f3n es obligatorio (m\u00e1ximo {MaxMotivo} caracteres).");
        var dias = dto?.PlazoDias ?? await PlazoDevolucionAsync(db, inst, ct);
        if (dias is < 1 or > MaxPlazoDias)
            return CatalogosEndpoints.Invalido("plazoDias", $"El plazo debe estar entre 1 y {MaxPlazoDias} d\u00edas.");
        if (sol.Estado is not (EstadoSolicitud.Recibida or EstadoSolicitud.EnEstudio))
            return Results.Conflict(new { error = $"Solo se puede devolver una solicitud Recibida o En estudio; la solicitud est\u00e1 {sol.Estado}." });

        var plazo = reloj.HoyCR().AddDays(dias);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var filas = await db.Solicitudes.Where(s => s.Id == id && s.InstitucionId == inst && (s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnEstudio))
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Estado, EstadoSolicitud.Devuelta).SetProperty(s => s.MotivoDevolucion, motivo).SetProperty(s => s.PlazoDevolucion, plazo), ct);
        if (filas != 1) return Results.Conflict(new { error = "La solicitud cambi\u00f3 de estado por otra petici\u00f3n; reintente." });
        await CadenaCarrera.ReiniciarAsync(db, inst, id, ct);
        await tx.CommitAsync(ct);
        // ValorAnterior alimenta la plantilla del aviso (GeneradorEventos): "plazo=yyyy-MM-dd|detalle".
        await bitacora.Registrar("carrera_solicitud_devuelta", "solicitud_carrera", id.ToString(), $"plazo={plazo:yyyy-MM-dd}|{motivo}", $"{sol.Estado}->Devuelta", ct);
        return Results.Ok(new DevueltaDto(id, EstadoSolicitud.Devuelta.ToString(), plazo));
    }

    private static async Task<IResult> ReenviarAsync(long id, HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db, IReloj reloj,
        IBitacoraServicio bitacora, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var sol = await db.Solicitudes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.InstitucionId == inst, ct);
        // Solo el propio solicitante; el resto no ve la existencia.
        if (sol is null || actor.PersonaId is not { } personaId || sol.PersonaId != personaId) return Results.NotFound();
        if (sol.Estado != EstadoSolicitud.Devuelta)
            return Results.Conflict(new { error = "Solo se puede reenviar una solicitud devuelta." });

        var conservarConfig = await db.ParametrosCarrera.AsNoTracking().Where(p => p.InstitucionId == inst).Select(p => (bool?)p.ConservarReciboEnDevolucion).FirstOrDefaultAsync(ct) ?? true;
        var dentroDePlazo = sol.PlazoDevolucion is { } limite && reloj.HoyCR() <= limite;
        var conservar = conservarConfig && dentroDePlazo;
        var nuevoRecibo = conservar ? sol.FechaRecibo : reloj.AhoraCR().ToUniversalTime();

        var filas = await db.Solicitudes.Where(s => s.Id == id && s.InstitucionId == inst && s.Estado == EstadoSolicitud.Devuelta)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Estado, EstadoSolicitud.Recibida).SetProperty(s => s.FechaRecibo, nuevoRecibo)
                .SetProperty(s => s.MotivoDevolucion, (string?)null).SetProperty(s => s.PlazoDevolucion, (DateOnly?)null), ct);
        if (filas != 1) return Results.Conflict(new { error = "La solicitud cambi\u00f3 de estado por otra petici\u00f3n; reintente." });
        await bitacora.Registrar("carrera_solicitud_reenviada", "solicitud_carrera", id.ToString(), null,
            $"recibo={(conservar ? "conservado" : "reiniciado")};dentroPlazo={dentroDePlazo}", ct);
        return Results.Ok(new ReenviadaDto(id, EstadoSolicitud.Recibida.ToString(), nuevoRecibo.ToOffset(OffsetCR), conservar));
    }

    private static async Task<int> PlazoDevolucionAsync(Gente360DbContext db, long inst, CancellationToken ct) =>
        await db.ParametrosCarrera.AsNoTracking().Where(p => p.InstitucionId == inst).Select(p => (int?)p.PlazoDevolucionDias).FirstOrDefaultAsync(ct) ?? ParametrosCarrera.PlazoDevolucionInicial;

    private static async Task<CadenaDto?> MapearCadenaAsync(Gente360DbContext db, long inst, EstadoCadenaCarrera cadena, SolicitudCarrera sol, Usuario actor, CancellationToken ct)
    {
        if (!cadena.Existe) return null;
        var ids = cadena.Pasos.Select(p => p.AprobadorPersonaId).Distinct().ToArray();
        var nombres = await db.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))), ct);
        return new CadenaDto(cadena.Pasos.Select(p => new PasoCadenaDto(p.Orden, nombres.GetValueOrDefault(p.AprobadorPersonaId, ""), p.Estado.ToString(), p.Fecha?.ToOffset(OffsetCR), p.Motivo, p.Orden == cadena.UltimoNivel)).ToList(),
            sol.Estado == EstadoSolicitud.EnEstudio && cadena.TocaAprobar(actor.PersonaId), cadena.ListaParaResolver, cadena.PuedeResolver(actor.PersonaId));
    }

    private static EstudioDto Mapear(EstudioCarreraResultado r, int plazoDevolucion, CadenaDto? cadena)
    {
        var s = r.Semaforo;
        var items = s.Items.Select(i => new ItemDto(i.Codigo, i.Etiqueta, i.Resultado.ToString(), i.Legal, i.Detalle, i.AtestadoTipo, i.AtestadoId)).ToList();
        CalculoDto? calculo = null;
        if (r.Calculo is { } c)
            calculo = new CalculoDto(c.Lineas.Select(l => new LineaDto(l.AtestadoTipo, l.AtestadoId, l.Nombre, l.Puntos, l.HorasSobrantes, l.Causa)).ToList(),
                c.PuntosNuevos, c.ValorPunto, c.MontoReferencia,
                new GlobalDto(c.Global.Decision.ToString(), c.Global.Motivo, c.Global.RequiereActualizarReferencia, c.Global.Compuesto, c.Global.Global, c.Global.Excedente));
        return new EstudioDto(r.Solicitud.Id, CarreraSolicitudesEndpoints.Numero(r.Solicitud.Id), r.Solicitud.PersonaId, r.Solicitud.Estado.ToString(),
            s.OrigenRequisitos.ToString(), s.PuedeAprobar, s.Bloqueos, s.Pendientes, items, new ExperienciaDto(s.Experiencia.Puntos, s.Experiencia.Norma), calculo, plazoDevolucion, cadena);
    }
}
