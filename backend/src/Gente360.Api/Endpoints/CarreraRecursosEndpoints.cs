using System.Globalization;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Recursos de impugnacion de carrera profesional (Inc 27, Task 23; spec 5.1 y 10).
/// POST /carrera/solicitudes/{id}/recurso: SOLO la persona solicitante (otro usuario: 404) y solo contra una solicitud Denegada; una sola impugnacion por resolucion (409).
/// El plazo son 3 dias habiles a partir de la notificacion (CalculadoraFechasCarrera.PlazoRecurso con los feriados de la institucion, el mismo computo de la denegacion);
/// presentado despues se REGISTRA con Extemporaneo=true (queda constancia) pero no puede acogerse.
/// POST /carrera/recursos/{id}/resolver: requiere <c>carrera.resolver</c>; resultado "Acogido" o "Rechazado" con fundamento. Separacion de funciones: ni la persona recurrente,
/// ni quien estudio, ni quien denego la solicitud resuelven el recurso. Acogido (con step-up) re-evalua la compuerta del servidor y consolida con la MISMA consolidacion atomica
/// de la resolucion (ConsolidarAsync); el rige se deriva de la fecha de recibo de la solicitud, o sea, es el de la resolucion impugnada y no el de la fecha del recurso.
/// </summary>
public static class CarreraRecursosEndpoints
{
    public sealed record PresentarRecursoDto(string? Tipo, string? Motivo);
    public sealed record ResolverRecursoDto(string? Resultado, string? Fundamento, List<CarreraEstudioEndpoints.JuicioDto>? Juicios, CarreraEstudioEndpoints.RequisitoManoDto? RequisitoAMano);
    public sealed record RecursoDto(long Id, long SolicitudId, string Tipo, DateOnly Fecha, DateOnly Plazo, bool Extemporaneo, string? Resultado);

    /// <param name="PuedeResolver">false con el motivo en <paramref name="Impedimento"/>: el caso se ve, pero esta persona no puede resolverlo.</param>
    public sealed record FilaRecursoDto(long Id, long SolicitudId, string Numero, long PersonaId, string Persona, string Tipo, DateOnly Fecha, DateOnly Plazo, bool Extemporaneo,
        string Motivo, string? MotivoDenegacion, string? Resultado, string? Fundamento, bool PuedeResolver, string? Impedimento);

    private const int MaxTexto = 2000;
    private static readonly EstadoSolicitud[] AcogibleDesde = [EstadoSolicitud.Denegada];

    public static void MapCarreraRecursos(this IEndpointRouteBuilder app)
    {
        app.MapPost("/carrera/solicitudes/{id:long}/recurso", PresentarAsync).RequireAuthorization();
        app.MapGet("/carrera/recursos", BandejaAsync).RequireAuthorization();
        app.MapPost("/carrera/recursos/{id:long}/resolver", ResolverAsync).RequireAuthorization();
    }

    private static RecursoDto Dto(RecursoCarrera r) => new(r.Id, r.SolicitudId, r.Tipo.ToString(), r.Fecha, r.Plazo, r.Extemporaneo, r.Resultado?.ToString());

    /// <summary>Recursos presentados (carrera.resolver + alcance de poblacion). estado: pendiente (por defecto) o resuelto.</summary>
    private static async Task<IResult> BandejaAsync(string? estado, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, Gente360DbContext db, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
            || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, CarreraConfiguracionEndpoints.Recurso, "resolver"))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        var resueltos = string.Equals(estado?.Trim(), "resuelto", StringComparison.OrdinalIgnoreCase);
        if (!resueltos && !string.IsNullOrWhiteSpace(estado) && !string.Equals(estado.Trim(), "pendiente", StringComparison.OrdinalIgnoreCase))
            return CatalogosEndpoints.Invalido("estado", "El estado debe ser pendiente o resuelto.");

        var visible = await alcance.ResolverAsync(actor, inst, ct);
        var q = from r in db.RecursosCarrera.AsNoTracking()
                join s in db.Solicitudes.AsNoTracking() on r.SolicitudId equals s.Id
                join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
                where r.InstitucionId == inst && s.InstitucionId == inst && p.InstitucionId == inst && (r.Resultado != null) == resueltos
                select new { r, s.PersonaId, s.ResolutorId, s.ResponsableEstudioId, s.MotivoDenegacion, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.UnidadId };
        if (!visible.EsTotal)
        {
            var unidades = visible.UnidadIds!.ToList();
            q = q.Where(x => x.UnidadId != null && unidades.Contains(x.UnidadId.Value));
        }
        var filas = await q.OrderBy(x => x.r.Plazo).ThenBy(x => x.r.Id).ToListAsync(ct);
        // Mismas causas de separacion de funciones que ResolverAsync: tambien cuenta quien calculo el estudio aunque ya no figure como responsable.
        var ids = filas.Select(x => x.r.SolicitudId.ToString(CultureInfo.InvariantCulture)).ToArray();
        var estudiadas = (await db.Bitacora.AsNoTracking().Where(b => b.InstitucionId == inst && b.Accion == "carrera_estudio_calculado" && b.Entidad == "solicitud_carrera"
            && b.UsuarioId == actor.Id && b.EntidadId != null && ids.Contains(b.EntidadId)).Select(b => b.EntidadId!).Distinct().ToListAsync(ct)).ToHashSet();
        return Results.Ok(filas.Select(x =>
        {
            var impedimento = x.r.Resultado is not null ? "El recurso ya fue resuelto."
                : actor.PersonaId is { } yo && yo == x.PersonaId ? "Es su propia solicitud."
                : x.ResolutorId == actor.Id ? "Usted resolvi\u00f3 la solicitud impugnada."
                : x.ResponsableEstudioId == actor.Id || estudiadas.Contains(x.r.SolicitudId.ToString(CultureInfo.InvariantCulture)) ? "Usted estudi\u00f3 la solicitud."
                : null;
            return new FilaRecursoDto(x.r.Id, x.r.SolicitudId, CarreraSolicitudesEndpoints.Numero(x.r.SolicitudId), x.PersonaId,
                string.Join(" ", new[] { x.Nombre, x.PrimerApellido, x.SegundoApellido }.Where(n => !string.IsNullOrWhiteSpace(n))),
                x.r.Tipo.ToString(), x.r.Fecha, x.r.Plazo, x.r.Extemporaneo, x.r.Motivo, x.MotivoDenegacion, x.r.Resultado?.ToString(), x.r.Fundamento, impedimento is null, impedimento);
        }).ToList());
    }

    private static async Task<IResult> PresentarAsync(long id, PresentarRecursoDto? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db,
        Gente360.Dominio.Vacaciones.IFeriadoRepositorio feriados, IReloj reloj, IBitacoraServicio bitacora, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var sol = await db.Solicitudes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.InstitucionId == inst, ct);
        // Solo el solicitante recurre su propia resolucion; para cualquier otro la solicitud no existe.
        if (sol is null || actor.PersonaId is not { } persona || persona != sol.PersonaId) return Results.NotFound();

        if (!Enum.TryParse<TipoRecurso>(cuerpo?.Tipo, true, out var tipo) || !Enum.IsDefined(tipo))
            return CatalogosEndpoints.Invalido("tipo", "El tipo de recurso debe ser Revocatoria o Apelacion.");
        var motivo = cuerpo?.Motivo?.Trim();
        if (string.IsNullOrEmpty(motivo) || motivo.Length > MaxTexto)
            return CatalogosEndpoints.Invalido("motivo", $"El fundamento del recurso es obligatorio (m\u00e1ximo {MaxTexto} caracteres).");
        if (sol.Estado != EstadoSolicitud.Denegada || sol.FechaResolucion is not { } notificada)
            return Results.Conflict(new { error = "Solo se puede presentar recurso contra una solicitud denegada." });

        var baseCr = DateOnly.FromDateTime(notificada.ToOffset(TimeSpan.FromHours(-6)).DateTime);
        var plazo = CalculadoraFechasCarrera.PlazoRecurso(baseCr, CalculadoraFechasCarrera.DiasHabilesRecurso, await feriados.FechasActivasAsync(inst, baseCr.Year, baseCr.Year + 1, ct));
        var hoy = reloj.HoyCR();
        var recurso = new RecursoCarrera { InstitucionId = inst, SolicitudId = id, Tipo = tipo, Fecha = hoy, Plazo = plazo, Extemporaneo = hoy > plazo, Motivo = motivo };
        db.RecursosCarrera.Add(recurso);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Results.Conflict(new { error = "Esta resoluci\u00f3n ya fue impugnada: solo cabe un recurso." });
        }
        await bitacora.Registrar("carrera_recurso_presentado", "recurso_carrera", recurso.Id.ToString(CultureInfo.InvariantCulture), null,
            $"solicitud={id};tipo={tipo};plazo={plazo:yyyy-MM-dd};extemporaneo={recurso.Extemporaneo}", ct);
        return Results.Created($"/carrera/recursos/{recurso.Id}", Dto(recurso));
    }

    private static async Task<IResult> ResolverAsync(long id, ResolverRecursoDto? cuerpo, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, Gente360DbContext db,
        IResolucionCarrera resolucion, IVerificadorStepUp stepUp, IBitacoraServicio bitacora, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var recurso = await db.RecursosCarrera.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.InstitucionId == inst, ct);
        if (recurso is null) return Results.NotFound();
        var (c, error) = await CarreraResolucionEndpoints.AutorizarAsync(recurso.SolicitudId, http, ctx, alcance, db, ct);
        if (error is not null) return error;
        var (actor, sol) = (c!.Actor, c.Sol);
        if (sol.ResolutorId == actor.Id)
            return Results.Json(new { error = "Separaci\u00f3n de funciones: quien resolvi\u00f3 la solicitud no resuelve el recurso." }, statusCode: StatusCodes.Status403Forbidden);

        if (!Enum.TryParse<ResultadoRecurso>(cuerpo?.Resultado, true, out var resultado) || !Enum.IsDefined(resultado))
            return CatalogosEndpoints.Invalido("resultado", "El resultado debe ser Acogido o Rechazado.");
        var fundamento = cuerpo?.Fundamento?.Trim();
        if (string.IsNullOrEmpty(fundamento) || fundamento.Length > MaxTexto)
            return CatalogosEndpoints.Invalido("fundamento", $"El fundamento de la resoluci\u00f3n del recurso es obligatorio (m\u00e1ximo {MaxTexto} caracteres).");
        if (recurso.Resultado is not null) return Results.Conflict(new { error = "El recurso ya fue resuelto." });

        if (resultado == ResultadoRecurso.Rechazado)
        {
            if (!await MarcarAsync(db, inst, id, resultado, actor.Id, fundamento, ct)) return Results.Conflict(new { error = "El recurso ya fue resuelto por otra petici\u00f3n." });
            await bitacora.Registrar("carrera_recurso_resuelto", "recurso_carrera", id.ToString(CultureInfo.InvariantCulture), null, $"solicitud={sol.Id};resultado=Rechazado", ct);
            return Results.Ok(new { id, resultado = "Rechazado", solicitudEstado = sol.Estado.ToString() });
        }

        if (recurso.Extemporaneo)
            return Results.Conflict(new { error = "El recurso es extempor\u00e1neo (present\u00f3 fuera de los 3 d\u00edas h\u00e1biles): solo puede rechazarse." });
        if (sol.Estado != EstadoSolicitud.Denegada) return CarreraResolucionEndpoints.EstadoNoResoluble(sol.Estado);

        // Misma compuerta del servidor que la resolucion: re-evalua el estudio; el rige sale del recibo (el de la resolucion impugnada).
        var juicios = cuerpo?.Juicios?.Select(j => new JuicioEntrada(j.Tipo, j.Id, j.Afin, j.Fundamento)).ToList();
        var aMano = cuerpo?.RequisitoAMano is { } m ? new RequisitoManoEntrada(m.GradoRequerido, m.Capacitaciones, m.Fuente) : null;
        var prep = await resolucion.PrepararAsync(sol, juicios, aMano, ct);
        if (prep.Plan is null)
        {
            if (prep.Error is not null) return Results.UnprocessableEntity(new { error = prep.Error });
            return Results.Conflict(new
            {
                error = "El recurso no se puede acoger: hay requisitos legales incumplidos o pendientes de revisar.",
                bloqueos = prep.Bloqueos, pendientes = prep.Pendientes,
            });
        }
        if (await stepUp.VerificarAsync(http, actor, inst, CarreraResolucionEndpoints.EntidadStepUp, sol.Id, ct) is { } errStepUp) return errStepUp;

        // UNA sola transaccion: la consolidacion reclama la solicitud (Denegada -> Resuelta) y, ya dentro de ella, el gancho reclama el recurso y escribe juicios y plan.
        // Quien pierde el reclamo de la solicitud no escribe nada; cualquier fallo, cancelacion o caida revierte TODO (el recurso sigue pendiente y se puede reintentar).
        var r = await resolucion.ConsolidarAsync(inst, sol.Id, AcogibleDesde, actor.Id, null, null, "stepup", ct, async token =>
        {
            if (!await MarcarAsync(db, inst, id, resultado, actor.Id, fundamento, token)) return false;
            await resolucion.GuardarJuiciosEnTransaccionAsync(sol, actor.Id, juicios, aMano, token);
            await resolucion.GuardarPlanEnTransaccionAsync(prep.Plan, token);
            return true;
        });
        if (r.Resultado != ResultadoConsolidacion.Resuelta)
        {
            return r.Resultado switch
            {
                ResultadoConsolidacion.NoExiste => Results.NotFound(),
                ResultadoConsolidacion.EstadoInvalido => Results.Conflict(new { error = "El recurso o la solicitud ya fueron resueltos por otra petici\u00f3n." }),
                _ => Results.Conflict(new { error = "No se pudo aplicar la resoluci\u00f3n del recurso; no se guard\u00f3 ning\u00fan cambio. Reintente." }),
            };
        }
        await bitacora.Registrar("carrera_recurso_resuelto", "recurso_carrera", id.ToString(CultureInfo.InvariantCulture), null,
            $"solicitud={sol.Id};resultado=Acogido;rige={r.Rige:yyyy-MM-dd};reconocimientos={r.Reconocimientos}", ct);
        return Results.Ok(new { id, resultado = "Acogido", solicitudEstado = EstadoSolicitud.Resuelta.ToString(), reconocimientos = r.Reconocimientos, puntos = r.Puntos, rige = r.Rige });
    }

    private static async Task<bool> MarcarAsync(Gente360DbContext db, long inst, long id, ResultadoRecurso resultado, long actorId, string fundamento, CancellationToken ct) =>
        await db.RecursosCarrera.Where(x => x.Id == id && x.InstitucionId == inst && x.Resultado == null)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Resultado, resultado).SetProperty(x => x.ResolutorId, actorId)
                .SetProperty(x => x.Fundamento, fundamento).SetProperty(x => x.FechaResultado, DateTimeOffset.UtcNow), ct) == 1;
}
