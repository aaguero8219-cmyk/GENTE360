using Gente360.Api.Seguridad;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Solicitud de reconocimiento de carrera (Inc 27, Task 13; HU-CAR-10).
/// POST /carrera/solicitudes: la persona la presenta desde Mi expediente, acotada a lo propio (enlace usuario-persona, sin id externo).
/// Solo admite atestados PROPIOS, VERIFICADOS (Atestado.EstadoVerificacion = Verificado) y sin reconocimiento Local previo (reconocimiento unico, spec 9;
/// IReconocimientoRepositorio.ExisteReconocimientoLocalAsync). Persiste los atestados elegidos en solicitud_carrera_atestado (misma transaccion). Nace Recibida (spec 10) con FechaRecibo = ahora en hora de Costa Rica (IReloj.AhoraCR).
/// Devuelve numero, fecha/hora de recibo y rige estimado (CalculadoraFechasCarrera: Ajuste por semestre; Ingreso y Traslado el primer dia del mes siguiente).
/// GET /carrera/solicitudes/bandeja: carrera.gestionar + alcance de poblacion (misma regla de unidad que los reportes y /personas/{id}/carrera).
/// </summary>
public static class CarreraSolicitudesEndpoints
{
    public sealed record AtestadoSolicitadoDto(string Tipo, long Id);
    public sealed record CrearSolicitudDto(string? Tipo, List<AtestadoSolicitadoDto>? Atestados);
    public sealed record SolicitudCreadaDto(long Id, string Numero, string Estado, DateTimeOffset FechaRecibo, DateOnly RigeEstimado, IReadOnlyList<string> Advertencias);
    public sealed record MiAtestadoDto(string Tipo, long Id, string Nombre, string EstadoVerificacion);
    public sealed record MiRecursoDto(long Id, string Tipo, DateOnly Fecha, bool Extemporaneo, string? Resultado, string? Fundamento);
    /// <summary>Solicitud vista por su propia persona: sin nombres de quienes la estudian o resuelven.</summary>
    public sealed record MiSolicitudDto(long Id, string Numero, string Tipo, string Estado, DateTimeOffset FechaRecibo, IReadOnlyList<MiAtestadoDto> Atestados,
        string? MotivoDevolucion, DateOnly? PlazoDevolucion, string? MotivoDenegacion, DateOnly? PlazoRecurso, MiRecursoDto? Recurso, decimal? PuntosOtorgados, DateOnly? Rige);
    public sealed record FilaBandejaDto(long Id, string Numero, long PersonaId, string Persona, long? UnidadId, string? Unidad, string Tipo, string Estado, DateTimeOffset FechaRecibo, bool LeCorresponde = false);

    private static readonly string[] TiposAtestado = ["GradoAcademico", "Capacitacion"];

    private static readonly TimeSpan OffsetCR = TimeSpan.FromHours(-6);

    public static string Numero(long id) => $"SC-{id:D6}";

    public static void MapCarreraSolicitudes(this IEndpointRouteBuilder app)
    {
        app.MapPost("/carrera/solicitudes", async (CrearSolicitudDto dto, HttpContext http, ContextoInstitucionPeticion ctx, IReloj reloj, Gente360DbContext db,
            IReconocimientoRepositorio reconocimientos, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } personaId)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            if (!Enum.TryParse<TipoSolicitud>(dto.Tipo, true, out var tipo) || !Enum.IsDefined(tipo))
                return Invalido("tipo", "El tipo de solicitud debe ser Ingreso, Ajuste o Traslado.");
            if (dto.Atestados is not { Count: > 0 })
                return Invalido("atestados", "Debe seleccionar al menos un atestado.");
            var distintos = dto.Atestados.Select(a => (a.Tipo, a.Id)).Distinct().ToList();
            foreach (var (tipoAt, id) in distintos)
            {
                if (!TiposAtestado.Contains(tipoAt))
                    return Invalido("atestados", "El tipo de atestado no es v\u00e1lido.");
                // Propio y de esta institucion (RLS + filtro explicito); la verificacion documental es el estado Verificado.
                var estado = tipoAt == "GradoAcademico"
                    ? await db.GradosAcademicos.AsNoTracking().Where(x => x.Id == id && x.InstitucionId == inst && x.PersonaId == personaId).Select(x => (EstadoVerificacion?)x.EstadoVerificacion).FirstOrDefaultAsync(ct)
                    : await db.Capacitaciones.AsNoTracking().Where(x => x.Id == id && x.InstitucionId == inst && x.PersonaId == personaId).Select(x => (EstadoVerificacion?)x.EstadoVerificacion).FirstOrDefaultAsync(ct);
                if (estado is null) return Invalido("atestados", "Uno de los atestados no existe o no es suyo.");
                if (estado != EstadoVerificacion.Verificado) return Invalido("atestados", "Solo se pueden solicitar atestados verificados.");
                if (await reconocimientos.ExisteReconocimientoLocalAsync(tipoAt, id, ct))
                    return Invalido("atestados", "Uno de los atestados ya fue reconocido y no admite una nueva solicitud.");
            }

            var recibo = reloj.AhoraCR();
            // Congela la cadena de aprobacion vigente al entrar en tramite (T21).
            var cadena = await db.ParametrosCarrera.AsNoTracking().Where(p => p.InstitucionId == inst).Select(p => p.TipoAprobacionId).FirstOrDefaultAsync(ct);
            var solicitud = new SolicitudCarrera { InstitucionId = inst, PersonaId = personaId, Tipo = tipo, FechaRecibo = recibo.ToUniversalTime(), Estado = EstadoSolicitud.Recibida, TipoAprobacionId = cadena };
            // Solicitud y atestados elegidos en la MISMA transaccion (T16-R2): el estudio los lee de la tabla hija.
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                db.Solicitudes.Add(solicitud);
                await db.SaveChangesAsync(ct);
                foreach (var (tipoAt, id) in distintos)
                    db.SolicitudesCarreraAtestados.Add(new SolicitudCarreraAtestado { InstitucionId = inst, SolicitudId = solicitud.Id, AtestadoTipo = tipoAt, AtestadoId = id });
                await CadenaCarrera.CopiarAsync(db, solicitud, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            var fecha = DateOnly.FromDateTime(recibo.DateTime);
            var rige = tipo == TipoSolicitud.Ajuste ? CalculadoraFechasCarrera.RigeAjuste(fecha) : CalculadoraFechasCarrera.RigeIngreso(fecha);
            await bitacora.Registrar("carrera_solicitud_creada", "solicitud_carrera", solicitud.Id.ToString(), null, $"tipo={tipo};atestados={distintos.Count}", ct);
            var salida = new SolicitudCreadaDto(solicitud.Id, Numero(solicitud.Id), solicitud.Estado.ToString(), recibo, rige,
                await AdvertenciasAsync(db, inst, personaId, distintos.Where(a => a.Tipo == "Capacitacion").Select(a => a.Id).ToArray(), ct));
            return Results.Created($"/carrera/solicitudes/{solicitud.Id}", salida);
        }).RequireAuthorization();

        app.MapGet("/me/carrera/solicitudes", async (HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db, CancellationToken ct) =>
        {
            var (inst, personaId, error) = await PropiaAsync(http, ctx, ct);
            return error ?? Results.Ok(await MiasAsync(db, inst, personaId, null, ct));
        }).RequireAuthorization();

        app.MapGet("/me/carrera/solicitudes/{id:long}", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db, CancellationToken ct) =>
        {
            var (inst, personaId, error) = await PropiaAsync(http, ctx, ct);
            if (error is not null) return error;
            return (await MiasAsync(db, inst, personaId, id, ct)) is [var s] ? Results.Ok(s) : Results.NotFound(); // ajena o inexistente: misma respuesta
        }).RequireAuthorization();

        app.MapGet("/carrera/solicitudes/bandeja", async (HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, Gente360DbContext db, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var autorizacion = http.RequestServices.GetRequiredService<IAutorizacion>();
            var consulta = autorizacion.PuedeConsultar(actor);
            // Quien aprueba un paso ve las solicitudes donde participa, aunque no gestione carrera ni tenga a la persona en su alcance.
            var asignadas = actor.PersonaId is { } yo
                ? await db.AprobacionesCarrera.AsNoTracking().Where(a => a.InstitucionId == inst && a.AprobadorPersonaId == yo && a.Estado != EstadoPasoAprobacion.Omitido).Select(a => a.SolicitudId).Distinct().ToListAsync(ct)
                : [];
            if (!consulta && asignadas.Count == 0 && !autorizacion.Puede(actor, CarreraConfiguracionEndpoints.Recurso, "ver")) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var visible = await alcance.ResolverAsync(actor, inst, ct);
            var q = from s in db.Solicitudes.AsNoTracking()
                    join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
                    join u in db.Unidades.AsNoTracking() on p.UnidadId equals u.Id into us
                    from u in us.DefaultIfEmpty()
                    where s.InstitucionId == inst
                    select new { s.Id, s.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.UnidadId, Unidad = u != null ? u.Nombre : null, s.Tipo, s.Estado, s.FechaRecibo };
            if (!consulta) q = q.Where(x => asignadas.Contains(x.Id));
            else if (!visible.EsTotal)
            {
                var unidades = visible.UnidadIds!;
                q = q.Where(x => (x.UnidadId != null && unidades.Contains(x.UnidadId.Value)) || asignadas.Contains(x.Id));
            }
            var cadenas = (await db.AprobacionesCarrera.AsNoTracking().Where(a => a.InstitucionId == inst && asignadas.Contains(a.SolicitudId)).ToListAsync(ct))
                .GroupBy(a => a.SolicitudId).ToDictionary(x => x.Key, x => new EstadoCadenaCarrera(x.ToList()));
            bool LeToca(long id, EstadoSolicitud estado) => estado == EstadoSolicitud.EnEstudio && cadenas.TryGetValue(id, out var c)
                && (c.TocaAprobar(actor.PersonaId) || (c.ListaParaResolver && c.PuedeResolver(actor.PersonaId)));
            var filas = (await q.ToListAsync(ct)).OrderByDescending(x => x.FechaRecibo).ThenByDescending(x => x.Id)
                .Select(x => new FilaBandejaDto(x.Id, Numero(x.Id), x.PersonaId,
                    string.Join(" ", new[] { x.Nombre, x.PrimerApellido, x.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s))),
                    x.UnidadId, x.Unidad, x.Tipo.ToString(), x.Estado.ToString(), x.FechaRecibo.ToOffset(OffsetCR), LeToca(x.Id, x.Estado))).ToList();
            return Results.Ok(filas);
        }).RequireAuthorization();
    }

    /// <summary>La bandeja y el estudio los consulta quien gestiona o quien resuelve (Inc 27.1): el resolutor necesita ver el caso para decidir.</summary>
    internal static bool PuedeConsultar(this IAutorizacion autorizacion, Usuario actor) =>
        autorizacion.Puede(actor, CarreraConfiguracionEndpoints.Recurso, "gestionar") || autorizacion.Puede(actor, CarreraConfiguracionEndpoints.Recurso, "resolver");

    /// <summary>Faltantes que no impiden presentar pero dejarian el curso sin puntos; se corrigen por devolucion.</summary>
    private static async Task<IReadOnlyList<string>> AdvertenciasAsync(Gente360DbContext db, long inst, long personaId, long[] cursoIds, CancellationToken ct)
    {
        if (cursoIds.Length == 0) return [];
        var con = await ComprobantesCarrera.CursosConComprobanteAsync(db, inst, personaId, cursoIds, ct);
        var propios = await db.Capacitaciones.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.PersonaId == personaId && cursoIds.Contains(c.Id) && c.Financiamiento == OrigenFinanciamiento.Propio)
            .OrderBy(c => c.Id).Select(c => new { c.Id, c.Nombre }).ToListAsync(ct);
        return propios.Where(c => !con.Contains(c.Id)).Select(c => $"Falta el comprobante de pago de '{c.Nombre}': sin \u00e9l el curso no otorga puntos.").ToList();
    }

    /// <summary>Solicitudes de la propia persona (id null = todas), la mas reciente primero.</summary>
    private static async Task<List<MiSolicitudDto>> MiasAsync(Gente360DbContext db, long inst, long personaId, long? id, CancellationToken ct)
    {
        var sols = await db.Solicitudes.AsNoTracking().Where(s => s.InstitucionId == inst && s.PersonaId == personaId && (id == null || s.Id == id))
            .OrderByDescending(s => s.Id).ToListAsync(ct);
        var ids = sols.Select(s => s.Id).ToArray();
        var sel = await db.SolicitudesCarreraAtestados.AsNoTracking().Where(a => a.InstitucionId == inst && ids.Contains(a.SolicitudId)).OrderBy(a => a.Id).ToListAsync(ct);
        var gradoIds = sel.Where(a => a.AtestadoTipo == "GradoAcademico").Select(a => a.AtestadoId).ToArray();
        var cursoIds = sel.Where(a => a.AtestadoTipo == "Capacitacion").Select(a => a.AtestadoId).ToArray();
        var grados = await db.GradosAcademicos.AsNoTracking().Where(g => g.InstitucionId == inst && g.PersonaId == personaId && gradoIds.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, g => (Nombre: g.Titulo, Estado: g.EstadoVerificacion.ToString()), ct);
        var cursos = await db.Capacitaciones.AsNoTracking().Where(c => c.InstitucionId == inst && c.PersonaId == personaId && cursoIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => (c.Nombre, Estado: c.EstadoVerificacion.ToString()), ct);
        var recursos = await db.RecursosCarrera.AsNoTracking().Where(r => r.InstitucionId == inst && ids.Contains(r.SolicitudId)).ToListAsync(ct);
        var lineas = await db.LineasResolucionCarrera.AsNoTracking().Where(l => l.InstitucionId == inst && ids.Contains(l.SolicitudId)).ToListAsync(ct);
        return sols.Select(s =>
        {
            var r = recursos.FirstOrDefault(x => x.SolicitudId == s.Id);
            // El plan se guarda al aprobar, pero solo cuenta cuando la solicitud quedo Resuelta (la firma puede estar pendiente).
            var otorgadas = s.Estado == EstadoSolicitud.Resuelta ? lineas.Where(l => l.SolicitudId == s.Id).ToList() : [];
            return new MiSolicitudDto(s.Id, Numero(s.Id), s.Tipo.ToString(), s.Estado.ToString(), s.FechaRecibo.ToOffset(OffsetCR),
                sel.Where(a => a.SolicitudId == s.Id).Select(a =>
                {
                    var (nombre, estado) = (a.AtestadoTipo == "GradoAcademico" ? grados : cursos).GetValueOrDefault(a.AtestadoId, ("(atestado no disponible)", ""));
                    return new MiAtestadoDto(a.AtestadoTipo, a.AtestadoId, nombre, estado);
                }).ToList(),
                s.MotivoDevolucion, s.PlazoDevolucion, s.MotivoDenegacion, s.PlazoRecurso,
                r is null ? null : new MiRecursoDto(r.Id, r.Tipo.ToString(), r.Fecha, r.Extemporaneo, r.Resultado?.ToString(), r.Fundamento),
                otorgadas.Count == 0 ? null : otorgadas.Sum(l => l.Puntos), otorgadas.Count == 0 ? null : otorgadas.Min(l => l.Rige));
        }).ToList();
    }

    private static async Task<(long Inst, long PersonaId, IResult? Error)> PropiaAsync(HttpContext http, ContextoInstitucionPeticion ctx, CancellationToken ct)
    {
        if (ctx.InstitucionId is not { } inst) return (0, 0, Results.StatusCode(StatusCodes.Status403Forbidden));
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return (0, 0, Results.StatusCode(StatusCodes.Status403Forbidden));
        return actor.PersonaId is { } p ? (inst, p, null) : (0, 0, Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." }));
    }

    private static IResult Invalido(string campo, string error) => Results.UnprocessableEntity(new { error, campo });
}
