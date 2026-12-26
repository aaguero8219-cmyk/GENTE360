using Gente360.Api.Seguridad;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Api.Endpoints;

/// <summary>Reglas de puntaje y valor del punto de Carrera Profesional (Inc 27). Lectura: autenticado. Escritura: carrera.configurar.</summary>
public static class CarreraReglasEndpoints
{
    public sealed record ReglaAlta(string? Regimen, string? TipoAtestado, decimal? PuntosPorUnidad, decimal? HorasPorPunto,
        decimal? MaxPuntosPorActividad, decimal? TopeTotalCapacitacion, int? AniosVigencia, string? Norma,
        DateOnly? VigenteDesde, DateOnly? VigenteHasta);

    public sealed record ReglaDto(long Id, string Regimen, string TipoAtestado, decimal? PuntosPorUnidad, decimal? HorasPorPunto,
        decimal? MaxPuntosPorActividad, decimal? TopeTotalCapacitacion, int AniosVigencia, string Norma,
        DateOnly VigenteDesde, DateOnly? VigenteHasta);

    public sealed record ValorPuntoAlta(decimal? Monto, string? Resolucion, DateOnly? VigenteDesde);

    public sealed record ValorPuntoDto(long Id, decimal Monto, string Resolucion, DateOnly VigenteDesde, DateOnly? VigenteHasta);

    private static ReglaDto A(ReglaCarrera r) => new(r.Id, r.Regimen.ToString(), r.TipoAtestado, r.PuntosPorUnidad, r.HorasPorPunto,
        r.MaxPuntosPorActividad, r.TopeTotalCapacitacion, r.AniosVigencia, r.Norma, r.VigenteDesde, r.VigenteHasta);

    private static ValorPuntoDto A(ValorPuntoCarrera v) => new(v.Id, v.Monto, v.Resolucion, v.VigenteDesde, v.VigenteHasta);

    private static IResult Rechazo(string campo, string mensaje) => Results.UnprocessableEntity(new { error = mensaje, campo });

    private static bool Traslape(Npgsql.PostgresException? ex) => ex is { SqlState: Npgsql.PostgresErrorCodes.ExclusionViolation };

    private static IResult? Validar(ReglaAlta a, out RegimenCarrera regimen)
    {
        regimen = default;
        if (!Enum.TryParse(a.Regimen, true, out regimen) || !Enum.IsDefined(regimen))
            return Rechazo("regimen", "El r\u00e9gimen debe ser AutoridadPresupuestaria, ServicioCivil o ReglamentoPropio.");
        if (string.IsNullOrWhiteSpace(a.TipoAtestado))
            return Rechazo("tipoAtestado", "El tipo de atestado es obligatorio.");
        if (string.IsNullOrWhiteSpace(a.Norma))
            return Rechazo("norma", "La norma que respalda la regla es obligatoria.");
        if (a.VigenteDesde is null)
            return Rechazo("vigenteDesde", "La fecha de inicio de vigencia es obligatoria.");
        if (a.VigenteHasta is { } h && h < a.VigenteDesde)
            return Rechazo("vigenteHasta", "La fecha final de vigencia no puede ser anterior a la inicial.");
        if (a.AniosVigencia is < 0)
            return Rechazo("aniosVigencia", "Los a\u00f1os de vigencia no pueden ser negativos.");
        if (a.PuntosPorUnidad is < 0 || a.HorasPorPunto is <= 0 || a.MaxPuntosPorActividad is < 0 || a.TopeTotalCapacitacion is < 0)
            return Rechazo("puntaje", "Los valores de puntaje deben ser positivos.");
        return null;
    }

    private static string Resumen(ReglaCarrera r) =>
        $"{r.Regimen}/{r.TipoAtestado}/puntos={r.PuntosPorUnidad}/horasPorPunto={r.HorasPorPunto}/maxPorActividad={r.MaxPuntosPorActividad}/topeCapacitacion={r.TopeTotalCapacitacion}/aniosVigencia={r.AniosVigencia}/norma={r.Norma}/vigenteDesde={r.VigenteDesde:yyyy-MM-dd}/vigenteHasta={r.VigenteHasta:yyyy-MM-dd}";

    private static void Aplicar(ReglaCarrera r, ReglaAlta a, RegimenCarrera regimen)
    {
        r.Regimen = regimen;
        r.TipoAtestado = a.TipoAtestado!.Trim();
        r.PuntosPorUnidad = a.PuntosPorUnidad;
        r.HorasPorPunto = a.HorasPorPunto;
        r.MaxPuntosPorActividad = a.MaxPuntosPorActividad;
        r.TopeTotalCapacitacion = a.TopeTotalCapacitacion;
        r.AniosVigencia = a.AniosVigencia ?? 0;
        r.Norma = a.Norma!.Trim();
        r.VigenteDesde = a.VigenteDesde!.Value;
        r.VigenteHasta = a.VigenteHasta;
    }

    public static void MapCarreraReglas(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/carrera/reglas").RequireAuthorization().RequierePermisoEscritura(CarreraConfiguracionEndpoints.Recurso, "configurar");

        g.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok((await db.ReglasCarrera.AsNoTracking().OrderBy(r => r.Regimen).ThenBy(r => r.TipoAtestado).ThenBy(r => r.VigenteDesde).ToListAsync(ct)).Select(A)));

        g.MapPost("/", async (ReglaAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (Validar(a, out var regimen) is { } err) return err;
            var r = new ReglaCarrera { InstitucionId = inst };
            Aplicar(r, a, regimen);
            db.ReglasCarrera.Add(r);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (Traslape(ex.InnerException as Npgsql.PostgresException))
            {
                return Results.Conflict(new { error = "Ya existe una regla para ese r\u00e9gimen y tipo de atestado con vigencia traslapada." });
            }
            await bitacora.Registrar("carrera_regla_creada", "regla_carrera", r.Id.ToString(), r.TipoAtestado, ct);
            return Results.Created($"/carrera/reglas/{r.Id}", A(r));
        });

        g.MapPut("/{id:long}", async (long id, ReglaAlta a, Gente360DbContext db, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (Validar(a, out var regimen) is { } err) return err;
            var r = await db.ReglasCarrera.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (r is null) return Results.NotFound();
            var antes = Resumen(r);
            Aplicar(r, a, regimen);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (Traslape(ex.InnerException as Npgsql.PostgresException))
            {
                return Results.Conflict(new { error = "Ya existe una regla para ese r\u00e9gimen y tipo de atestado con vigencia traslapada." });
            }
            await bitacora.Registrar("carrera_regla_modificada", "regla_carrera", r.Id.ToString(), antes, Resumen(r), ct);
            return Results.Ok(A(r));
        });

        var v = app.MapGroup("/carrera/valor-punto").RequireAuthorization().RequierePermisoEscritura(CarreraConfiguracionEndpoints.Recurso, "configurar");

        v.MapGet("/", async (Gente360DbContext db, CancellationToken ct) =>
            Results.Ok((await db.ValoresPuntoCarrera.AsNoTracking().OrderByDescending(x => x.VigenteDesde).ToListAsync(ct)).Select(A)));

        v.MapPost("/", async (ValorPuntoAlta a, Gente360DbContext db, ContextoInstitucionPeticion ctx, IBitacoraServicio bitacora, CancellationToken ct) =>
        {
            if (ctx.InstitucionId is not { } inst) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (a.Monto is not > 0) return Rechazo("monto", "El monto del punto debe ser mayor que cero.");
            if (string.IsNullOrWhiteSpace(a.Resolucion)) return Rechazo("resolucion", "La resoluci\u00f3n que fija el valor es obligatoria.");
            if (a.VigenteDesde is not { } desde) return Rechazo("vigenteDesde", "La fecha de inicio de vigencia es obligatoria.");

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await db.ValoresPuntoCarrera.AnyAsync(x => x.VigenteDesde >= desde, ct))
                return Results.Conflict(new { error = "El nuevo valor debe iniciar despu\u00e9s de la vigencia de los valores existentes." });
            var abierto = await db.ValoresPuntoCarrera.FirstOrDefaultAsync(x => x.VigenteHasta == null, ct);
            if (abierto is not null) abierto.VigenteHasta = desde.AddDays(-1);
            var n = new ValorPuntoCarrera { InstitucionId = inst, Monto = a.Monto.Value, Resolucion = a.Resolucion.Trim(), VigenteDesde = desde };
            db.ValoresPuntoCarrera.Add(n);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            await bitacora.Registrar("carrera_valor_punto_creado", "valor_punto_carrera", n.Id.ToString(), n.Monto.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
            return Results.Created($"/carrera/valor-punto/{n.Id}", A(n));
        });
    }
}
