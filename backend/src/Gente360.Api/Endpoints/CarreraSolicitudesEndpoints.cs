using Gente360.Api.Seguridad;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Comun;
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
    public sealed record SolicitudCreadaDto(long Id, string Numero, string Estado, DateTimeOffset FechaRecibo, DateOnly RigeEstimado);
    public sealed record FilaBandejaDto(long Id, string Numero, long PersonaId, string Persona, long? UnidadId, string? Unidad, string Tipo, string Estado, DateTimeOffset FechaRecibo);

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
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            var fecha = DateOnly.FromDateTime(recibo.DateTime);
            var rige = tipo == TipoSolicitud.Ajuste ? CalculadoraFechasCarrera.RigeAjuste(fecha) : CalculadoraFechasCarrera.RigeIngreso(fecha);
            await bitacora.Registrar("carrera_solicitud_creada", "solicitud_carrera", solicitud.Id.ToString(), null, $"tipo={tipo};atestados={distintos.Count}", ct);
            var salida = new SolicitudCreadaDto(solicitud.Id, Numero(solicitud.Id), solicitud.Estado.ToString(), recibo, rige);
            return Results.Created($"/carrera/solicitudes/{solicitud.Id}", salida);
        }).RequireAuthorization();

        app.MapGet("/carrera/solicitudes/bandeja", async (HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, Gente360DbContext db, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
                || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, CarreraConfiguracionEndpoints.Recurso, "gestionar"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var visible = await alcance.ResolverAsync(actor, inst, ct);
            var q = from s in db.Solicitudes.AsNoTracking()
                    join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
                    join u in db.Unidades.AsNoTracking() on p.UnidadId equals u.Id into us
                    from u in us.DefaultIfEmpty()
                    where s.InstitucionId == inst
                    select new { s.Id, s.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.UnidadId, Unidad = u != null ? u.Nombre : null, s.Tipo, s.Estado, s.FechaRecibo };
            if (!visible.EsTotal)
            {
                var unidades = visible.UnidadIds!;
                q = q.Where(x => x.UnidadId != null && unidades.Contains(x.UnidadId.Value));
            }
            var filas = (await q.ToListAsync(ct)).OrderByDescending(x => x.FechaRecibo).ThenByDescending(x => x.Id)
                .Select(x => new FilaBandejaDto(x.Id, Numero(x.Id), x.PersonaId,
                    string.Join(" ", new[] { x.Nombre, x.PrimerApellido, x.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s))),
                    x.UnidadId, x.Unidad, x.Tipo.ToString(), x.Estado.ToString(), x.FechaRecibo.ToOffset(OffsetCR))).ToList();
            return Results.Ok(filas);
        }).RequireAuthorization();
    }

    private static IResult Invalido(string campo, string error) => Results.UnprocessableEntity(new { error, campo });
}
