using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.HorasExtra;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Horas extra: la jefatura solicita para un funcionario de su poblacion. La jefatura (proponente) se deriva
/// del actor autenticado, nunca del cuerpo. Solicitar no usa permiso: se gatea por poblacion.
/// </summary>
public static class HorasExtraEndpoints
{
    public sealed record LineaAltaDto(DateOnly Fecha, decimal Horas);
    public sealed record SolicitudAlta(long PersonaId, string? Justificacion, IReadOnlyList<LineaAltaDto>? Lineas);

    public sealed record SolicitudDto(long Id, long PersonaId, long? UnidadId, long ProponentePersonaId, string Justificacion,
        EstadoSolicitudHoraExtra Estado, int NivelActual, decimal TotalHoras, decimal CostoEstimadoTotal,
        decimal SalarioBaseSnapshot, int DivisorSnapshot, DateTimeOffset FechaCreacion);

    public sealed record LineaDto(long Id, DateOnly Fecha, decimal Horas, TipoHoraExtra Tipo, decimal FactorAplicado,
        decimal CostoEstimado, bool ExcedeTope);

    public sealed record PasoDto(long Id, int Orden, long AprobadorPersonaId, EstadoPasoAprobacionHE Estado,
        long? ResueltoPor, DateTimeOffset? Fecha, string? Motivo);

    public sealed record DetalleDto(SolicitudDto Solicitud, IReadOnlyList<LineaDto> Lineas, IReadOnlyList<PasoDto> Cadena);

    private static SolicitudDto Dto(SolicitudHoraExtra s) => new(s.Id, s.PersonaId, s.UnidadId, s.ProponentePersonaId,
        s.Justificacion, s.Estado, s.NivelActual, s.TotalHoras, s.CostoEstimadoTotal, s.SalarioBaseSnapshot,
        s.DivisorSnapshot, s.FechaCreacion);

    private static DetalleDto Dto(SolicitudHoraExtraDetalle d) => new(Dto(d.Cabecera),
        d.Lineas.Select(l => new LineaDto(l.Id, l.Fecha, l.Horas, l.Tipo, l.FactorAplicado, l.CostoEstimado, l.ExcedeTope)).ToList(),
        d.Cadena.Select(p => new PasoDto(p.Id, p.Orden, p.AprobadorPersonaId, p.Estado, p.ResueltoPor, p.Fecha, p.Motivo)).ToList());

    private static IResult Invalido(string campo, string mensaje) =>
        Results.BadRequest(new { error = mensaje, campo });

    public static void MapHorasExtra(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/horas-extra").RequireAuthorization();

        g.MapPost("", async (SolicitudAlta a, HttpContext http, ContextoInstitucionPeticion ctx, ISolicitudHoraExtraRepositorio repo,
            INombramientoRepositorio nombramientos, IAlcancePoblacion alcance, IReloj reloj, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } proponente)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });

            // Gate por poblacion: la persona objetivo debe estar en el alcance del actor (admin/total pasa).
            var visible = await alcance.ResolverAsync(actor, inst, ct);
            if (!visible.EsTotal)
            {
                var nom = await nombramientos.VigenteEnAsync(inst, a.PersonaId, reloj.HoyCR(), ct);
                if (!visible.Permite(nom?.UnidadId)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (string.IsNullOrWhiteSpace(a.Justificacion))
                return Invalido("justificacion", "La justificaci\u00f3n es obligatoria.");
            if (a.Lineas is not { Count: > 0 })
                return Invalido("lineas", "Debe indicar al menos una l\u00ednea (fecha y horas).");
            var hoy = reloj.HoyCR();
            if (a.Lineas.Any(l => l.Fecha < hoy))
                return Invalido("lineas", "No se pueden solicitar horas extra en fechas pasadas.");
            if (a.Lineas.Any(l => l.Horas <= 0))
                return Invalido("lineas", "Las horas de cada l\u00ednea deben ser mayores que cero.");
            if (a.Justificacion.Trim().Length > 1000)
                return Invalido("justificacion", "La justificaci00f3n no puede superar los 1000 caracteres.");
            if (a.Lineas.Any(l => l.Horas > 24))
                return Invalido("lineas", "Las horas de una l\u00ednea no pueden superar 24.");
            if (a.Lineas.Any(l => decimal.Round(l.Horas, 2) != l.Horas))
                return Invalido("lineas", "Las horas admiten como m\u00e1ximo 2 decimales.");

            var (res, id) = await repo.CrearAsync(inst, a.PersonaId, proponente, a.Justificacion.Trim(),
                a.Lineas.Select(l => new LineaAlta(l.Fecha, l.Horas)).ToList(), actor.Id, ct);
            switch (res)
            {
                case ResultadoCrearHE.Creada:
                    var det = await repo.ObtenerAsync(inst, id!.Value, ct);
                    return Results.Created($"/horas-extra/{id}", Dto(det!));
                case ResultadoCrearHE.SinSalarioBase:
                    return Results.Conflict(new { error = "El funcionario no tiene un nombramiento vigente con plaza y salario base definido." });
                case ResultadoCrearHE.PersonaInexistente:
                    return Results.NotFound(new { error = "El funcionario no existe." });
                case ResultadoCrearHE.FechaRepetida:
                    return Invalido("lineas", "No puede repetirse una fecha en las l\u00edneas.");
                case ResultadoCrearHE.FechaPasada:
                    return Invalido("lineas", "No se pueden solicitar horas extra en fechas pasadas.");
                default:
                    return Invalido("lineas", "Debe indicar al menos una l\u00ednea (fecha y horas).");
            }
        });

        g.MapGet("", async (EstadoSolicitudHoraExtra? estado, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudHoraExtraRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (ActorHelper.EsAdminInstitucion(actor))
                return Results.Ok((await repo.ListarPorInstitucionAsync(inst, estado, ct)).Select(Dto));
            if (actor.PersonaId is not { } persona)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            var propias = await repo.ListarPorProponenteAsync(inst, persona, ct);
            return Results.Ok(propias.Where(s => estado is null || s.Estado == estado).Select(Dto));
        });

        g.MapGet("/{id:long}", async (long id, HttpContext http, ContextoInstitucionPeticion ctx,
            ISolicitudHoraExtraRepositorio repo, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var det = await repo.ObtenerAsync(inst, id, ct);
            if (det is null) return Results.NotFound();
            // Visible para: admin, la jefatura proponente, el funcionario beneficiado y los aprobadores de su cadena.
            var yo = actor.PersonaId;
            var permitido = ActorHelper.EsAdminInstitucion(actor)
                || (yo is { } p && (det.Cabecera.ProponentePersonaId == p || det.Cabecera.PersonaId == p
                    || det.Cadena.Any(c => c.AprobadorPersonaId == p)));
            return permitido ? Results.Ok(Dto(det)) : Results.NotFound();
        });
    }
}
