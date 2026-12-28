using System.Globalization;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Lecturas de Carrera Profesional (Inc 27, Task 12a). Sin tablas nuevas.
/// Monto de un reconocimiento = Puntos x ValorPuntoSnapshot (el mismo "monto" que NovedadCarrera.Valor; el pago mensual es Valor x Proporcion,
/// y la referencia mensual usa proporcion 1: el mes completo). Los totales suman ese monto.
/// Autorizacion de "mi carrera" espejo de /me/discapacidad y /personas/{id}/discapacidad: lo propio sin permiso extra (enlace usuario-persona);
/// la de otra persona exige carrera.ver y alcance de poblacion (fuera de alcance = 404). Los reportes exigen carrera.gestionar.
/// </summary>
public static class CarreraConsultaEndpoints
{
    public sealed record LineaTiempoDto(long Id, string Tipo, string Origen, decimal Puntos, decimal Monto, DateOnly Rige,
        DateOnly? UltimoDiaPago, string Estado, bool SinVencimiento, bool SinVencimientoEnRevision, string? CausaCierre,
        string? AtestadoTipo = null, long? AtestadoId = null);

    public sealed record SaldoHorasDto(string Modalidad, decimal HorasRecibidas, decimal HorasUsadas, decimal HorasDisponibles, decimal HorasPerdidas);

    public sealed record MiCarreraDto(long PersonaId, decimal PuntosVigentes, decimal MontoReferenciaMensual, DateOnly? ProximoVencimiento,
        IReadOnlyList<SaldoHorasDto> SaldoHoras, IReadOnlyList<LineaTiempoDto> LineaTiempo);

    public sealed record FilaVigenciaDto(long ReconocimientoId, long PersonaId, string Persona, long? UnidadId, string? Unidad, string Tipo,
        decimal Puntos, decimal Monto, DateOnly Rige, DateOnly? UltimoDiaPago, bool SinVencimiento);

    public sealed record VigenciaDto(DateOnly Fecha, decimal TotalPuntos, decimal TotalMonto, IReadOnlyList<FilaVigenciaDto> Filas);

    public sealed record GrupoVencimientoDto(string Mes, long? UnidadId, string? Unidad, string Tipo, int Cantidad, decimal Puntos, decimal Monto);

    public sealed record VencimientosDto(DateOnly Desde, DateOnly Hasta, decimal TotalMonto, IReadOnlyList<GrupoVencimientoDto> Grupos);

    public static void MapCarreraConsulta(this IEndpointRouteBuilder app)
    {
        // Lo propio: solo el enlace usuario-persona, sin id externo.
        app.MapGet("/me/carrera", async (HttpContext http, ContextoInstitucionPeticion ctx, Gente360DbContext db, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (actor.PersonaId is not { } personaId)
                return Results.Conflict(new { error = "Tu usuario no est\u00e1 ligado a un funcionario." });
            return Results.Ok(await ConstruirAsync(db, inst, personaId, ct));
        }).RequireAuthorization();

        // De otra persona: carrera.ver + alcance de poblacion (fuera de alcance o inexistente = 404).
        app.MapGet("/personas/{id:long}/carrera", async (long id, HttpContext http, ContextoInstitucionPeticion ctx, IPersonaRepositorio personas,
            Gente360DbContext db, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var actor = await ActorHelper.CargarAsync(http, ct);
            if (actor is not { InstitucionId: not null } || actor.InstitucionId != inst
                || !http.RequestServices.GetRequiredService<IAutorizacion>().Puede(actor, CarreraConfiguracionEndpoints.Recurso, "ver"))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (!await AlcanceHelper.EnAlcanceAsync(actor, inst, id, personas, http.RequestServices.GetRequiredService<IAlcancePoblacion>(), ct)
                || await personas.ObtenerAsync(inst, id, ct) is null) return Results.NotFound();
            return Results.Ok(await ConstruirAsync(db, inst, id, ct));
        }).RequireAuthorization();

        var g = app.MapGroup("/carrera/reportes").RequireAuthorization().RequierePermiso(CarreraConfiguracionEndpoints.Recurso, "gestionar");

        // Vigencia a una fecha: Rige <= fecha y (sin vencimiento o ultimo dia de pago >= fecha). Los Historicos cuentan si estaban vigentes
        // a esa fecha; los Anulados nunca. Fecha por defecto: hoy (CR).
        g.MapGet("/vigencia", async (DateOnly? fecha, ContextoInstitucionPeticion ctx, IReloj reloj, Gente360DbContext db, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var f = fecha ?? reloj.HoyCR();
            var filas = (await Vigentes(db, inst, f).ToListAsync(ct)).OrderBy(x => x.Persona).ThenBy(x => x.Rige).ToList();
            var dto = filas.Select(x => new FilaVigenciaDto(x.Id, x.PersonaId, x.Persona, x.UnidadId, x.Unidad, Tipo(x.AtestadoTipo, x.Origen),
                x.Puntos, x.Puntos * x.Valor, x.Rige, x.UltimoDiaPago, x.SinVencimiento)).ToList();
            return Results.Ok(new VigenciaDto(f, dto.Sum(x => x.Puntos), dto.Sum(x => x.Monto), dto));
        });

        // Vencimientos (ultimo dia de pago) dentro de [desde, hasta], de reconocimientos Vigentes con vencimiento, por mes/unidad/tipo.
        // Por defecto: de hoy a 12 meses.
        g.MapGet("/vencimientos", async (DateOnly? desde, DateOnly? hasta, ContextoInstitucionPeticion ctx, IReloj reloj, Gente360DbContext db, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var d = desde ?? reloj.HoyCR();
            var h = hasta ?? d.AddMonths(12);
            if (h < d) return Results.UnprocessableEntity(new { error = "La fecha final no puede ser anterior a la inicial.", campo = "hasta" });
            var filas = await (from r in db.Reconocimientos.AsNoTracking()
                               join p in db.Personas.AsNoTracking() on r.PersonaId equals p.Id
                               join u in db.Unidades.AsNoTracking() on p.UnidadId equals u.Id into us
                               from u in us.DefaultIfEmpty()
                               where r.InstitucionId == inst && r.Estado == EstadoReconocimiento.Vigente && !r.SinVencimiento
                                   && r.UltimoDiaPago != null && r.UltimoDiaPago >= d && r.UltimoDiaPago <= h
                               select new { r.UltimoDiaPago, p.UnidadId, Unidad = u != null ? u.Nombre : null, r.AtestadoTipo, r.Origen, r.Puntos, Valor = r.ValorPuntoSnapshot })
                .ToListAsync(ct);
            var grupos = filas
                .GroupBy(x => (Mes: x.UltimoDiaPago!.Value.ToString("yyyy-MM", CultureInfo.InvariantCulture), x.UnidadId, x.Unidad, Tipo: Tipo(x.AtestadoTipo, x.Origen)))
                .Select(x => new GrupoVencimientoDto(x.Key.Mes, x.Key.UnidadId, x.Key.Unidad, x.Key.Tipo, x.Count(), x.Sum(y => y.Puntos), x.Sum(y => y.Puntos * y.Valor)))
                .OrderBy(x => x.Mes).ThenBy(x => x.Unidad).ThenBy(x => x.Tipo).ToList();
            return Results.Ok(new VencimientosDto(d, h, grupos.Sum(x => x.Monto), grupos));
        });
    }

    private sealed record FilaVig(long Id, long PersonaId, string Nombre, string PrimerApellido, string? SegundoApellido, long? UnidadId, string? Unidad, string? AtestadoTipo, OrigenReconocimiento Origen,
        decimal Puntos, decimal Valor, DateOnly Rige, DateOnly? UltimoDiaPago, bool SinVencimiento)
    {
        public string Persona => string.Join(" ", new[] { Nombre, PrimerApellido, SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    private static IQueryable<FilaVig> Vigentes(Gente360DbContext db, long inst, DateOnly fecha) =>
        from r in db.Reconocimientos.AsNoTracking()
        join p in db.Personas.AsNoTracking() on r.PersonaId equals p.Id
        join u in db.Unidades.AsNoTracking() on p.UnidadId equals u.Id into us
        from u in us.DefaultIfEmpty()
        where r.InstitucionId == inst && r.Estado != EstadoReconocimiento.Anulado && r.Rige <= fecha
            && (r.SinVencimiento || (r.UltimoDiaPago != null && r.UltimoDiaPago >= fecha))
        select new FilaVig(r.Id, r.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido,
            p.UnidadId, u != null ? u.Nombre : null, r.AtestadoTipo, r.Origen, r.Puntos, r.ValorPuntoSnapshot, r.Rige, r.UltimoDiaPago, r.SinVencimiento);

    private static string Tipo(string? atestadoTipo, OrigenReconocimiento origen) => atestadoTipo ?? origen.ToString();

    private static async Task<MiCarreraDto> ConstruirAsync(Gente360DbContext db, long inst, long personaId, CancellationToken ct)
    {
        var recs = await db.Reconocimientos.AsNoTracking().Where(r => r.InstitucionId == inst && r.PersonaId == personaId)
            .OrderByDescending(r => r.Rige).ThenByDescending(r => r.Id).ToListAsync(ct);
        var vigentes = recs.Where(r => r.Estado == EstadoReconocimiento.Vigente).ToList();
        var proximo = vigentes.Where(r => !r.SinVencimiento && r.UltimoDiaPago != null).Select(r => r.UltimoDiaPago).Min();
        var saldos = await db.SaldosHorasCarrera.AsNoTracking().Where(s => s.InstitucionId == inst && s.PersonaId == personaId).ToListAsync(ct);
        var saldoDto = saldos.GroupBy(s => s.Modalidad).OrderBy(x => x.Key)
            .Select(x => new SaldoHorasDto(x.Key.ToString(), x.Sum(s => s.HorasRecibidas), x.Sum(s => s.HorasUsadas), x.Sum(s => s.HorasDisponibles), x.Sum(s => s.HorasPerdidas))).ToList();
        var linea = recs.Select(r => new LineaTiempoDto(r.Id, Tipo(r.AtestadoTipo, r.Origen), r.Origen.ToString(), r.Puntos, r.Puntos * r.ValorPuntoSnapshot, r.Rige,
            r.UltimoDiaPago, r.Estado.ToString(), r.SinVencimiento, r.SinVencimientoEnRevision, r.CausaCierre?.ToString(), r.AtestadoTipo, r.AtestadoId)).ToList();
        return new MiCarreraDto(personaId, vigentes.Sum(r => r.Puntos), vigentes.Sum(r => r.Puntos * r.ValorPuntoSnapshot), proximo, saldoDto, linea);
    }
}
