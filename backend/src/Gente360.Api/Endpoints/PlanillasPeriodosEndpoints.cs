using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Calendario de periodos de pago (HU-PLA-05). Dentro del grupo /planillas: consulta con planilla.ver; genera y ajusta fechas
/// planilla.configurar. Los periodos de un anio se generan completos y continuan donde termino el ultimo.
/// </summary>
public static class PlanillasPeriodosEndpoints
{
    public sealed record PeriodoDto(long Id, int Anio, int Numero, string Frecuencia, DateOnly Desde, DateOnly Hasta,
        DateOnly CorteNovedades, DateOnly? FechaAdelanto, DateOnly FechaPago, string Estado);

    /// <param name="Inicio">Primer dia del calendario; solo se admite cuando la institucion aun no tiene periodos.</param>
    /// <param name="DiasPagoAntes">Dias entre el pago y el fin del periodo.</param>
    /// <param name="DiasCorteAntes">Dias entre el corte de novedades y el pago.</param>
    public sealed record Generacion(int? Anio, DateOnly? Inicio, int? DiasPagoAntes, int? DiasCorteAntes);

    public sealed record AjusteFechas(DateOnly? CorteNovedades, DateOnly? FechaPago, DateOnly? FechaAdelanto = null);

    private const int MaxDias = 15;

    public static void MapPlanillasPeriodos(this RouteGroupBuilder planillas)
    {
        planillas.MapGet("/periodos", ListarAsync);
        var configurar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "configurar");
        configurar.MapPost("/periodos/generar", GenerarAsync);
        configurar.MapPut("/periodos/{id:long}", AjustarAsync);
    }

    private static async Task<IResult> ListarAsync(int? anio, IContextoInstitucion ctx, PlanillasDbContext db, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var lista = await db.Periodos.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (anio == null || x.Anio == anio))
            .OrderBy(x => x.Desde).ToListAsync(ct);
        return Results.Ok(lista.Select(Mapear));
    }

    private static async Task<IResult> GenerarAsync(Generacion cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, IReloj dia, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var hoy = dia.HoyCR();

        var errores = new Dictionary<string, string[]>();
        if (cuerpo.Anio is not { } anio || anio < hoy.Year - 1 || anio > hoy.Year + 2)
        {
            errores["anio"] = [$"Indique un a\u00f1o entre {hoy.Year - 1} y {hoy.Year + 2}."];
            anio = 0;
        }
        if (cuerpo.DiasPagoAntes is not (>= 0 and <= MaxDias)) errores["diasPagoAntes"] = [$"Indique de 0 a {MaxDias} d\u00edas."];
        if (cuerpo.DiasCorteAntes is not (>= 0 and <= MaxDias)) errores["diasCorteAntes"] = [$"Indique de 0 a {MaxDias} d\u00edas."];
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        var config = await db.Configuraciones.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst, ct);
        if (config?.FrecuenciaPago is not { } frec)
            return Results.Conflict(new { mensaje = "Defina primero la frecuencia de pago en la configuraci\u00f3n de planilla." });

        var ultimo = await db.Periodos.AsNoTracking().Where(x => x.InstitucionId == inst).OrderByDescending(x => x.Hasta).FirstOrDefaultAsync(ct);
        DateOnly inicio;
        if (ultimo is null)
        {
            inicio = cuerpo.Inicio ?? new DateOnly(anio, 1, 1);
            if (inicio.Year != anio)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["inicio"] = ["El inicio debe pertenecer al a\u00f1o indicado."] });
        }
        else
        {
            inicio = ultimo.Hasta.AddDays(1);
            if (cuerpo.Inicio is { } pedido && pedido != inicio)
                return Results.Conflict(new { mensaje = $"El calendario debe continuar el {Fecha(inicio)}, sin d\u00edas sin cubrir." });
            if (inicio.Year > anio) return Results.Conflict(new { mensaje = $"El calendario de {anio} ya est\u00e1 completo." });
            if (inicio.Year < anio) return Results.Conflict(new { mensaje = $"Genere primero el calendario de {inicio.Year}." });
        }

        if (GeneradorPeriodos.Generar(anio, frec, inicio) is not { } tramos)
            return Results.Conflict(new { mensaje = $"Con la frecuencia actual, el calendario no puede iniciar el {Fecha(inicio)}: la mensual inicia el d\u00eda 1 y la quincenal, el 1 o el 16." });

        var numero = ultimo?.Anio == anio ? ultimo.Numero : 0;
        var ahora = reloj.GetUtcNow();
        var nuevos = new List<PeriodoPago>(tramos.Count);
        foreach (var t in tramos)
        {
            var pago = GeneradorPeriodos.DiaHabilAnterior(t.Hasta.AddDays(-cuerpo.DiasPagoAntes!.Value));
            var corte = pago.AddDays(-cuerpo.DiasCorteAntes!.Value);
            if (corte < t.Desde)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["diasCorteAntes"] = [$"El corte quedar\u00eda antes de iniciar el periodo del {Fecha(t.Desde)}; use menos d\u00edas."],
                });
            DateOnly? adelanto = config.AdelantoQuincenal ? GeneradorPeriodos.Adelanto(t.Desde) : null;
            if (adelanto >= pago)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["diasPagoAntes"] = ["El pago final quedar\u00eda antes del adelanto; use menos d\u00edas."],
                });
            nuevos.Add(new PeriodoPago
            {
                InstitucionId = inst, Anio = anio, Numero = ++numero, Frecuencia = frec, Desde = t.Desde, Hasta = t.Hasta,
                CorteNovedades = corte, FechaAdelanto = adelanto, FechaPago = pago, CreadoPor = actor, CreadoEn = ahora,
            });
        }

        // De uno en uno y en orden: la BD exige que cada periodo inicie al dia siguiente del anterior.
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            foreach (var p in nuevos)
            {
                db.Periodos.Add(p);
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation or PostgresErrorCodes.CheckViolation })
        {
            return Results.Conflict(new { mensaje = "Otra persona gener\u00f3 el calendario al mismo tiempo; vuelva a consultarlo." });
        }

        await bitacora.Registrar("periodos_generados", "periodo_pago", anio.ToString(CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(new { anio, periodos = nuevos.Count, frecuencia = frec.ToString() }), ct);
        return Results.Ok(nuevos.Select(Mapear));
    }

    private static async Task<IResult> AjustarAsync(long id, AjusteFechas cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        IContextoUsuario usuario, IBitacoraServicio bitacora, CancellationToken ct)
    {
        if (usuario.UsuarioId is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var p = await db.Periodos.FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (p is null) return Results.NotFound();
        if (p.Estado != EstadoPeriodo.Abierto) return Results.Conflict(new { mensaje = "El periodo est\u00e1 cerrado." });

        var corte = cuerpo.CorteNovedades ?? p.CorteNovedades;
        var pago = cuerpo.FechaPago ?? p.FechaPago;
        var adelanto = cuerpo.FechaAdelanto ?? p.FechaAdelanto;
        var errores = new Dictionary<string, string[]>();
        if (corte < p.Desde) errores["corteNovedades"] = ["El corte no puede ser anterior al inicio del periodo."];
        else if (corte > pago) errores["corteNovedades"] = ["El corte no puede ser posterior al pago."];
        if (pago > p.Hasta.AddDays(MaxDias)) errores["fechaPago"] = [$"El pago no puede pasar de {MaxDias} d\u00edas despu\u00e9s del fin del periodo."];
        if (adelanto is not null && p.Frecuencia != FrecuenciaPago.Mensual) errores["fechaAdelanto"] = ["El adelanto solo aplica al pago mensual."];
        else if (adelanto < p.Desde || adelanto >= pago) errores["fechaAdelanto"] = ["El adelanto debe estar dentro del periodo y antes del pago final."];
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        p.CorteNovedades = corte;
        p.FechaAdelanto = adelanto;
        p.FechaPago = pago;
        await db.SaveChangesAsync(ct);
        await bitacora.Registrar("periodo_ajustado", "periodo_pago", id.ToString(CultureInfo.InvariantCulture),
            JsonSerializer.Serialize(new { p.Anio, p.Numero, corte, adelanto, pago }), ct);
        return Results.Ok(Mapear(p));
    }

    private static string Fecha(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static PeriodoDto Mapear(PeriodoPago p) => new(p.Id, p.Anio, p.Numero, p.Frecuencia.ToString(), p.Desde, p.Hasta,
        p.CorteNovedades, p.FechaAdelanto, p.FechaPago, p.Estado.ToString());
}
