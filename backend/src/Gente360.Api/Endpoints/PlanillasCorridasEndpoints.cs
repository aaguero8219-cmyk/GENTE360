using System.Globalization;
using System.Text.Json;
using Gente360.Api.Planillas;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Corridas;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.Motor;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Corridas de precalculo (Inc 35, spec 8.1 y 8.2). Lanzar y anular con planilla.calcular; ver corridas, resultados y el detalle por persona
/// con planilla.ver (el detalle deja rastro en bitacora, sin montos). El calculo lo hace el <see cref="CorridasWorker"/> en segundo plano.
/// Montos como texto con punto decimal. Ninguna ruta paga.
/// </summary>
public static class PlanillasCorridasEndpoints
{
    public const int TamanoPagina = 50;
    private const string EntidadResultado = "resultado_planilla";

    public sealed record SolicitudCorrida(long? PeriodoId);

    public sealed record CorridaDto(long Id, long PeriodoId, string Estado, int Total, int Listas, string VersionMotor, long SolicitadaPor,
        DateTimeOffset SolicitadaEn, DateTimeOffset? IniciadaEn, DateTimeOffset? TerminadaEn, long? AnuladaPor, DateTimeOffset? AnuladaEn,
        int Intentos, string? CodigoError, string? MensajeError, DateTimeOffset? ProximoIntentoEn);

    public sealed record AlertaDto(string Codigo, string Mensaje);

    public sealed record ResultadoResumenDto(long Id, long PersonaId, string Nombre, string Identificacion, string Bruto, string RebajasLey,
        string OtrasRebajas, string Neto, string CargasPatronales, bool ConError, string? CodigoError, string? MensajeError, bool RequiereRevision,
        IReadOnlyList<AlertaDto> Alertas);

    public sealed record TotalesDto(int Personas, int ConError, int RequierenRevision, string Bruto, string CargasPersona, string Renta,
        string RebajasLey, string OtrasRebajas, string Neto, string CargasPatronales);

    public sealed record PaginaResultadosDto(CorridaDto Corrida, int Pagina, int TamanoPagina, int TotalFiltrado, TotalesDto Totales,
        IReadOnlyList<ResultadoResumenDto> Resultados);

    public sealed record LineaDto(int Orden, string Clase, string Origen, string Descripcion, string? Base, string? Cantidad, string? Tasa, string Monto,
        string? MontoSolicitado, string Explicacion, bool Cotiza, bool GravaRenta, bool SumaAguinaldo, bool SumaSalarioEscolar, string? Diferencia);

    public sealed record GrupoLineasDto(string Clase, IReadOnlyList<LineaDto> Lineas, string Total);

    public sealed record DetalleResultadoDto(long Id, long CorridaId, string EstadoCorrida, long PeriodoId, long PersonaId, string Nombre,
        string Identificacion, string Bruto, string CargasPersona, string Renta, string OtrasRebajas, string Neto, string CargasPatronales,
        bool ConError, string? CodigoError, string? MensajeError, bool RequiereRevision, IReadOnlyList<AlertaDto> Alertas,
        IReadOnlyList<GrupoLineasDto> Grupos, long? CorridaAnteriorId, IReadOnlyList<LineaDto> LineasRetiradas);

    private static readonly ClaseLinea[] OrdenClases = [ClaseLinea.Pago, ClaseLinea.CargaPersona, ClaseLinea.Renta, ClaseLinea.Rebajo, ClaseLinea.CargaPatronal];

    public static void MapPlanillasCorridas(this RouteGroupBuilder planillas)
    {
        planillas.MapGet("/corridas", ListarAsync);
        planillas.MapGet("/corridas/{id:long}/resultados", ResultadosAsync);
        planillas.MapGet("/resultados/{id:long}", DetalleAsync);

        var calcular = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "calcular");
        calcular.MapPost("/corridas", LanzarAsync);
        calcular.MapPost("/corridas/{id:long}/anular", AnularAsync);
    }

    private static string Cifra(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    private static string? Cifra(decimal? v) => v is { } x ? Cifra(x) : null;

    private static string CifraLibre(decimal v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    public static string? MensajeError(string? codigo) => codigo switch
    {
        null => null,
        "sin_escala" => "La categor\u00eda de la persona no tiene monto en una escala salarial aprobada.",
        "jornada_sin_proporcion" => "La jornada del nombramiento no tiene proporci\u00f3n confirmada.",
        "plus_sin_concepto" => "Un plus reconocido no tiene concepto de pago aprobado y vigente.",
        "plus_sin_valor" => "Un plus reconocido no tiene valor para el puesto en el periodo.",
        "componente_no_permitido_en_global" => "La persona tiene salario global y un componente que no lo permite.",
        "esquema_inconsistente" => "El esquema salarial del perfil de pago no coincide con el de la escala.",
        "parametro_no_aprobado" => "Falta un par\u00e1metro legal aprobado para calcular a la persona.",
        "rebajo_invalido" => "Una rebaja aprobada tiene datos incompletos para su forma.",
        "neto_negativo" => "El c\u00e1lculo dar\u00eda un neto negativo.",
        "frecuencia_no_soportada" => "La frecuencia o el inicio del periodo no se pueden calcular.",
        "sin_concepto_base" => "No hay concepto de salario base aprobado y vigente.",
        "sin_concepto_carrera" => "No hay concepto de carrera profesional aprobado y vigente.",
        "concepto_carrera_ambiguo" => "Hay m\u00e1s de un concepto de carrera profesional vigente.",
        "sin_valor_punto_carrera" => "No hay valor del punto de carrera vigente en el periodo.",
        "pago_manual_sin_concepto" => "Un pago manual aprobado no tiene concepto vigente.",
        "rebajo_sin_concepto_vigente" => "Una rebaja aprobada no tiene concepto vigente.",
        ProcesadorCorrida.CodigoErrorInterno => "Error interno al calcular a la persona; avise a soporte.",
        _ => "La persona no se pudo calcular.",
    };

    private static CorridaDto Mapear(Corrida c) => new(c.Id, c.PeriodoId, c.Estado.ToString(), c.Total, c.Listas, c.VersionMotor, c.SolicitadaPor,
        c.SolicitadaEn, c.IniciadaEn, c.TerminadaEn, c.AnuladaPor, c.AnuladaEn, c.Intentos, c.CodigoError, MensajeErrorCorrida(c.CodigoError),
        c.ProximoIntentoEn);

    /// <summary>Falla de la corrida (no de una persona): texto fijo, sin montos.</summary>
    public static string? MensajeErrorCorrida(string? codigo) => codigo switch
    {
        null => null,
        "fallo_parametros" => "No se pudieron leer los par\u00e1metros legales del periodo.",
        "fallo_armado" => "No se pudieron leer los datos de las personas del periodo.",
        "fallo_guardado" => "No se pudieron guardar los resultados.",
        "fallo_cierre" => "No se pudo cerrar la corrida.",
        _ => "La corrida no se pudo procesar.",
    };

    private static Task Registrar(IBitacoraServicio bitacora, string accion, Corrida c, CancellationToken ct) =>
        bitacora.Registrar(accion, ProcesadorCorrida.EntidadCorrida, c.Id.ToString(CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(new { corridaId = c.Id, periodoId = c.PeriodoId }), ct);

    private static IResult EnCurso() =>
        Results.Conflict(new { codigo = "corrida_en_curso", mensaje = "El periodo ya tiene una corrida pendiente o en proceso." });

    // ---------------------------------------------------------------- lanzar y anular

    private static async Task<IResult> LanzarAsync(SolicitudCorrida cuerpo, IContextoInstitucion ctx, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (cuerpo.PeriodoId is not { } periodoId) return PlanillasInsumosComun.Error("periodoId", "Indique el periodo.");
        var periodo = await db.Periodos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodoId && p.InstitucionId == inst, ct);
        if (periodo is null) return Results.NotFound();
        if (periodo.Estado != EstadoPeriodo.Abierto)
            return Results.Conflict(new { codigo = "periodo_cerrado", mensaje = "El periodo est\u00e1 cerrado." });
        if (await db.Corridas.AnyAsync(c => c.InstitucionId == inst && c.PeriodoId == periodoId
                && (c.Estado == EstadoCorrida.Pendiente || c.Estado == EstadoCorrida.EnProceso), ct))
            return EnCurso();

        var t = reloj.GetUtcNow();
        var corrida = new Corrida
        {
            InstitucionId = inst, PeriodoId = periodoId, Estado = EstadoCorrida.Pendiente, VersionMotor = CorridasWorker.VersionMotor,
            SolicitadaPor = actor, SolicitadaEn = t.AddTicks(-(t.Ticks % 10)),
        };
        db.Corridas.Add(corrida);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return EnCurso();
        }
        await Registrar(bitacora, "corrida_solicitada", corrida, ct);
        return Results.Accepted($"/planillas/corridas/{corrida.Id}/resultados", Mapear(corrida));
    }

    /// <summary>Solo se anula una corrida Pendiente o Terminada (la que esta en proceso termina primero). Nada se borra.</summary>
    private static async Task<IResult> AnularAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, IContextoUsuario usuario,
        IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var c = await db.Corridas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (c is null) return Results.NotFound();
        var t = reloj.GetUtcNow();
        t = t.AddTicks(-(t.Ticks % 10));
        // Condicional: si el worker la tomo entre la lectura y aqui, no se anula.
        var n = await db.Corridas.Where(x => x.Id == id && x.InstitucionId == inst
                && (x.Estado == EstadoCorrida.Pendiente || x.Estado == EstadoCorrida.Terminada))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoCorrida.Anulada).SetProperty(x => x.AnuladaPor, actor).SetProperty(x => x.AnuladaEn, t), ct);
        if (n == 0)
            return Results.Conflict(new { codigo = "corrida_no_anulable", mensaje = "Solo se anula una corrida pendiente o terminada." });
        c = await db.Corridas.AsNoTracking().FirstAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        await Registrar(bitacora, "corrida_anulada", c, ct);
        return Results.Ok(Mapear(c));
    }

    // ---------------------------------------------------------------- lectura

    private static async Task<IResult> ListarAsync(long? periodoId, IContextoInstitucion ctx, PlanillasDbContext db, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var q = db.Corridas.AsNoTracking().Where(c => c.InstitucionId == inst);
        if (periodoId is { } p) q = q.Where(c => c.PeriodoId == p);
        var lista = await q.OrderByDescending(c => c.Id).Take(100).ToListAsync(ct);
        return Results.Ok(lista.Select(Mapear).ToList());
    }

    private static async Task<IResult> ResultadosAsync(long id, string? alerta, int? pagina, IContextoInstitucion ctx, PlanillasDbContext db,
        Gente360DbContext general, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var corrida = await db.Corridas.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.InstitucionId == inst, ct);
        if (corrida is null) return Results.NotFound();
        var n = Math.Max(1, pagina ?? 1);

        var todos = db.ResultadosPersona.AsNoTracking().Where(r => r.InstitucionId == inst && r.CorridaId == id);
        var tot = await todos.GroupBy(_ => 1).Select(g => new
        {
            Personas = g.Count(),
            ConError = g.Count(r => r.ConError),
            Revision = g.Count(r => r.RequiereRevision),
            Bruto = g.Sum(r => r.Bruto), Cargas = g.Sum(r => r.CargasPersona), Renta = g.Sum(r => r.Renta), Otras = g.Sum(r => r.OtrasRebajas),
            Neto = g.Sum(r => r.Neto), Patronales = g.Sum(r => r.CargasPatronales),
        }).FirstOrDefaultAsync(ct);
        var totales = tot is null
            ? new TotalesDto(0, 0, 0, Cifra(0m), Cifra(0m), Cifra(0m), Cifra(0m), Cifra(0m), Cifra(0m), Cifra(0m))
            : new TotalesDto(tot.Personas, tot.ConError, tot.Revision, Cifra(tot.Bruto), Cifra(tot.Cargas), Cifra(tot.Renta), Cifra(tot.Cargas + tot.Renta),
                Cifra(tot.Otras), Cifra(tot.Neto), Cifra(tot.Patronales));

        var filtrado = todos;
        if (!string.IsNullOrWhiteSpace(alerta))
        {
            var codigo = alerta.Trim();
            filtrado = filtrado.Where(r => db.ResultadosAlerta.Any(a => a.InstitucionId == inst && a.ResultadoId == r.Id && a.Codigo == codigo));
        }
        var totalFiltrado = await filtrado.CountAsync(ct);
        var pag = await filtrado.OrderByDescending(r => r.ConError).ThenByDescending(r => r.RequiereRevision).ThenBy(r => r.Id)
            .Skip((n - 1) * TamanoPagina).Take(TamanoPagina).ToListAsync(ct);
        var ids = pag.Select(r => r.Id).ToList();
        var alertas = (await db.ResultadosAlerta.AsNoTracking().Where(a => a.InstitucionId == inst && ids.Contains(a.ResultadoId))
            .OrderBy(a => a.Id).ToListAsync(ct)).ToLookup(a => a.ResultadoId);
        var personas = await Personas(general, inst, pag.Select(r => r.PersonaId).Distinct().ToList(), ct);

        var filas = pag.Select(r =>
        {
            var (nombre, ident) = personas.GetValueOrDefault(r.PersonaId, ("", ""));
            return new ResultadoResumenDto(r.Id, r.PersonaId, nombre, ident, Cifra(r.Bruto), Cifra(r.CargasPersona + r.Renta), Cifra(r.OtrasRebajas),
                Cifra(r.Neto), Cifra(r.CargasPatronales), r.ConError, r.CodigoError, MensajeError(r.CodigoError), r.RequiereRevision,
                alertas[r.Id].Select(a => new AlertaDto(a.Codigo, a.Mensaje)).ToList());
        }).ToList();
        return Results.Ok(new PaginaResultadosDto(Mapear(corrida), n, TamanoPagina, totalFiltrado, totales, filas));
    }

    private static async Task<Dictionary<long, (string Nombre, string Identificacion)>> Personas(Gente360DbContext general, long inst, List<long> ids,
        CancellationToken ct) =>
        (await general.Personas.AsNoTracking().Where(p => p.InstitucionId == inst && ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.NumeroIdentificacion }).ToListAsync(ct))
        .ToDictionary(p => p.Id, p => (string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s))),
            p.NumeroIdentificacion));

    /// <summary>
    /// Detalle de una persona: lineas agrupadas por clase, alertas y, por linea, la diferencia contra la corrida Sustituida mas reciente del
    /// periodo (anterior a esta), emparejando por concepto (clase, origen, descripcion) y luego por (clase, origen) en orden. Sin corrida
    /// anterior, la diferencia es null.
    /// </summary>
    private static async Task<IResult> DetalleAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IBitacoraServicio bitacora, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var r = await db.ResultadosPersona.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (r is null) return Results.NotFound();
        var corrida = await db.Corridas.AsNoTracking().FirstAsync(c => c.Id == r.CorridaId && c.InstitucionId == inst, ct);
        var lineas = await db.ResultadosLinea.AsNoTracking().Where(l => l.InstitucionId == inst && l.ResultadoId == id).OrderBy(l => l.Orden).ToListAsync(ct);
        var alertas = await db.ResultadosAlerta.AsNoTracking().Where(a => a.InstitucionId == inst && a.ResultadoId == id).OrderBy(a => a.Id)
            .Select(a => new AlertaDto(a.Codigo, a.Mensaje)).ToListAsync(ct);

        var anteriorId = await db.Corridas.AsNoTracking()
            .Where(c => c.InstitucionId == inst && c.PeriodoId == corrida.PeriodoId && c.Estado == EstadoCorrida.Sustituida && c.Id < corrida.Id)
            .OrderByDescending(c => c.Id).Select(c => (long?)c.Id).FirstOrDefaultAsync(ct);
        List<ResultadoLinea>? previas = null;
        if (anteriorId is { } aid)
        {
            var previo = await db.ResultadosPersona.AsNoTracking()
                .Where(x => x.InstitucionId == inst && x.CorridaId == aid && x.PersonaId == r.PersonaId).Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);
            previas = previo is { } pid
                ? await db.ResultadosLinea.AsNoTracking().Where(l => l.InstitucionId == inst && l.ResultadoId == pid).OrderBy(l => l.Orden).ToListAsync(ct)
                : [];
        }

        // Emparejamiento: primero por (clase, origen, descripcion), que identifica el concepto (la descripcion de un pago o rebaja es el
        // nombre de su concepto); lo que sobre, por (clase, origen) en orden de aparicion.
        var restantes = previas?.ToList() ?? [];
        var pareja = new Dictionary<ResultadoLinea, ResultadoLinea>();
        foreach (var l in lineas)
        {
            var p = restantes.FirstOrDefault(x => x.Clase == l.Clase && x.Origen == l.Origen && x.Descripcion == l.Descripcion);
            if (p is null) continue;
            pareja[l] = p;
            restantes.Remove(p);
        }
        foreach (var l in lineas.Where(l => !pareja.ContainsKey(l)))
        {
            var p = restantes.FirstOrDefault(x => x.Clase == l.Clase && x.Origen == l.Origen);
            if (p is null) continue;
            pareja[l] = p;
            restantes.Remove(p);
        }
        LineaDto A(ResultadoLinea l, string? diferencia) => new(l.Orden, l.Clase.ToString(), l.Origen, l.Descripcion, Cifra(l.Base),
            l.Cantidad is { } c ? CifraLibre(c) : null, l.Tasa is { } t ? CifraLibre(t) : null, Cifra(l.Monto), Cifra(l.MontoSolicitado), l.Explicacion,
            l.Cotiza, l.GravaRenta, l.SumaAguinaldo, l.SumaSalarioEscolar, diferencia);
        var dtos = new List<(ClaseLinea Clase, LineaDto Dto)>();
        foreach (var l in lineas)
        {
            string? dif = null;
            if (previas is not null)
            {
                var antes = pareja.TryGetValue(l, out var p) ? p.Monto : 0m;
                dif = Cifra(l.Monto - antes);
            }
            dtos.Add((l.Clase, A(l, dif)));
        }
        var retiradas = restantes.OrderBy(l => l.Orden).Select(l => A(l, Cifra(-l.Monto))).ToList();

        var grupos = OrdenClases.Select(k => (k, dtos.Where(d => d.Clase == k).Select(d => d.Dto).ToList()))
            .Where(g => g.Item2.Count > 0)
            .Select(g => new GrupoLineasDto(g.k.ToString(), g.Item2, Cifra(lineas.Where(l => l.Clase == g.k).Sum(l => l.Monto))))
            .ToList();

        var personas = await Personas(general, inst, [r.PersonaId], ct);
        var (nombre, ident) = personas.GetValueOrDefault(r.PersonaId, ("", ""));

        await bitacora.Registrar("resultado_planilla_consultado", EntidadResultado, id.ToString(CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(new { resultadoId = id, personaId = r.PersonaId }), ct);

        return Results.Ok(new DetalleResultadoDto(r.Id, r.CorridaId, corrida.Estado.ToString(), corrida.PeriodoId, r.PersonaId, nombre, ident,
            Cifra(r.Bruto), Cifra(r.CargasPersona), Cifra(r.Renta), Cifra(r.OtrasRebajas), Cifra(r.Neto), Cifra(r.CargasPatronales), r.ConError,
            r.CodigoError, MensajeError(r.CodigoError), r.RequiereRevision, alertas, grupos, anteriorId, retiradas));
    }
}
