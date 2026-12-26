using Gente360.Api.Seguridad;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Estudio y validacion de requisitos de una solicitud de carrera (Inc 27, Task 16; HU-CAR-07/09/11).
/// GET /carrera/solicitudes/{id}/estudio: semaforo Cumple/NoCumple/PorRevisar por requisito (esquema salarial, puesto, jornada, evaluacion y, por atestado,
/// titulo requisito, financiamiento, fecha del curso, reconocimiento unico y afinidad), el origen del requisito del puesto y la experiencia con 0 puntos y su norma.
/// POST /carrera/solicitudes/{id}/estudio/calcular: mismo semaforo con los juicios de afinidad (fundamento obligatorio) y el requisito a mano que envia el analista,
/// mas el calculo de puntos (cursos por modalidad con saldo, grados) y el control de salario global. No persiste ni cambia el estado: resolver/devolver son tareas posteriores.
/// Ambos exigen carrera.gestionar y alcance de poblacion sobre la persona de la solicitud (fuera de alcance o inexistente = 404).
/// </summary>
public static class CarreraEstudioEndpoints
{
    public sealed record JuicioDto(string Tipo, long Id, bool? Afin, string? Fundamento);
    public sealed record RequisitoManoDto(string? GradoRequerido, List<string>? Capacitaciones, string? Fuente);
    public sealed record CalcularDto(List<JuicioDto>? Juicios, RequisitoManoDto? RequisitoAMano);

    public sealed record ItemDto(string Codigo, string Etiqueta, string Resultado, bool Legal, string Detalle, string? AtestadoTipo, long? AtestadoId);
    public sealed record ExperienciaDto(decimal Puntos, string Norma);
    public sealed record LineaDto(string AtestadoTipo, long AtestadoId, string Nombre, decimal Puntos, decimal HorasSobrantes, string? Causa);
    public sealed record GlobalDto(string Decision, string Motivo, bool RequiereActualizarReferencia, decimal? Compuesto, decimal? Global, decimal? Excedente);
    public sealed record CalculoDto(IReadOnlyList<LineaDto> Lineas, decimal PuntosNuevos, decimal ValorPunto, decimal MontoReferencia, GlobalDto Global);
    public sealed record EstudioDto(long SolicitudId, string Numero, long PersonaId, string Estado, string OrigenRequisitos, bool PuedeAprobar,
        IReadOnlyList<string> Bloqueos, IReadOnlyList<string> Pendientes, IReadOnlyList<ItemDto> Items, ExperienciaDto Experiencia, CalculoDto? Calculo);

    public static void MapCarreraEstudio(this IEndpointRouteBuilder app)
    {
        app.MapGet("/carrera/solicitudes/{id:long}/estudio", (long id, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance, Gente360DbContext db,
            IEstudioCarrera estudio, CancellationToken ct) => EstudiarAsync(id, false, null, http, ctx, alcance, db, estudio, null, ct)).RequireAuthorization();

        app.MapPost("/carrera/solicitudes/{id:long}/estudio/calcular", (long id, CalcularDto? dto, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance,
            Gente360DbContext db, IEstudioCarrera estudio, IBitacoraServicio bitacora, CancellationToken ct) =>
            EstudiarAsync(id, true, dto, http, ctx, alcance, db, estudio, bitacora, ct)).RequireAuthorization();
    }

    private static async Task<IResult> EstudiarAsync(long id, bool calcular, CalcularDto? dto, HttpContext http, ContextoInstitucionPeticion ctx, IAlcancePoblacion alcance,
        Gente360DbContext db, IEstudioCarrera estudio, IBitacoraServicio? bitacora, CancellationToken ct)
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
            if (!visible.Permite(unidad)) return Results.NotFound(); // fuera de alcance: no revela existencia
        }

        var juicios = dto?.Juicios?.Select(j => new JuicioEntrada(j.Tipo, j.Id, j.Afin, j.Fundamento)).ToList();
        var aMano = dto?.RequisitoAMano is { } m ? new RequisitoManoEntrada(m.GradoRequerido, m.Capacitaciones, m.Fuente) : null;
        var r = await estudio.EstudiarAsync(sol, calcular, juicios, aMano, ct);
        if (calcular && bitacora is not null)
            await bitacora.Registrar("carrera_estudio_calculado", "solicitud_carrera", sol.Id.ToString(), null,
                $"puntos={r.Calculo?.PuntosNuevos};aprobable={r.Semaforo.PuedeAprobar}", ct);
        return Results.Ok(Mapear(r));
    }

    private static EstudioDto Mapear(EstudioCarreraResultado r)
    {
        var s = r.Semaforo;
        var items = s.Items.Select(i => new ItemDto(i.Codigo, i.Etiqueta, i.Resultado.ToString(), i.Legal, i.Detalle, i.AtestadoTipo, i.AtestadoId)).ToList();
        CalculoDto? calculo = null;
        if (r.Calculo is { } c)
            calculo = new CalculoDto(c.Lineas.Select(l => new LineaDto(l.AtestadoTipo, l.AtestadoId, l.Nombre, l.Puntos, l.HorasSobrantes, l.Causa)).ToList(),
                c.PuntosNuevos, c.ValorPunto, c.MontoReferencia,
                new GlobalDto(c.Global.Decision.ToString(), c.Global.Motivo, c.Global.RequiereActualizarReferencia, c.Global.Compuesto, c.Global.Global, c.Global.Excedente));
        return new EstudioDto(r.Solicitud.Id, CarreraSolicitudesEndpoints.Numero(r.Solicitud.Id), r.Solicitud.PersonaId, r.Solicitud.Estado.ToString(),
            s.OrigenRequisitos.ToString(), s.PuedeAprobar, s.Bloqueos, s.Pendientes, items, new ExperienciaDto(s.Experiencia.Puntos, s.Experiencia.Norma), calculo);
    }
}
