using System.Globalization;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using static Gente360.Api.Endpoints.PlanillasInsumosComun;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Pluses reconocidos a la persona (Inc 33.2, HU-PLA-09): la unica via para pagar un plus. Se consultan con planilla.ver, se
/// proponen y se cierran con planilla.calcular; aprobar y rechazar van por la bandeja "Por revisar"
/// (PlanillasPersonasEndpoints, tipo "componente"). Cantidades y montos viajan como texto con punto decimal. La bitacora lleva
/// solo ids (entidad persona_planilla), nunca cantidad ni monto.
/// </summary>
public static class PlanillasComponentesEndpoints
{
    public sealed record AltaComponente(long? PlusId, string? Cantidad, string? Monto, string? Respaldo, DateOnly? VigenteDesde);

    public sealed record CierreComponente(DateOnly? Hasta);

    private const decimal CantidadMax = 9999999.99m;
    private const decimal MontoMax = 9999999999999999.99m;

    public static void MapPlanillasComponentes(this RouteGroupBuilder planillas)
    {
        planillas.MapGet("/personas/{personaId:long}/componentes", ListarAsync);
        var calcular = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "calcular");
        calcular.MapPost("/personas/{personaId:long}/componentes", ProponerAsync);
        calcular.MapPost("/componentes/{id:long}/cerrar", CerrarAsync);
    }

    /// <summary>Texto con punto decimal, a lo sumo dos decimales y sin pasar el maximo de la columna.</summary>
    public static bool TryDecimal2(string? texto, decimal max, out decimal valor)
    {
        valor = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;
        if (!decimal.TryParse(texto.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out valor))
            return false;
        return valor == Math.Round(valor, 2) && Math.Abs(valor) <= max;
    }

    /// <summary>
    /// La BD guarda microsegundos: se trunca antes de guardar para que la version que devuelve el alta sea la misma con la que
    /// luego se resuelve (propuestoEn).
    /// </summary>
    private static DateTimeOffset AMicrosegundos(DateTimeOffset t) => t.AddTicks(-(t.Ticks % 10));

    public static IResult PlusSinConcepto() => Results.Conflict(new
    {
        codigo = "plus_sin_concepto",
        mensaje = "El plus est\u00e1 inactivo o no tiene concepto de planilla; no se puede pagar.",
    });

    public static IResult ExcluidoGlobal() => Results.Conflict(new
    {
        codigo = "componente_excluido_global",
        mensaje = "La persona tiene salario global en esa vigencia y el concepto de este plus no se admite en ese esquema.",
    });

    private static async Task<IResult> ListarAsync(long personaId, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        if (!await general.Personas.AsNoTracking().AnyAsync(x => x.Id == personaId && x.InstitucionId == inst, ct)) return Results.NotFound();
        var lista = await db.ComponentesPersona.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.PersonaId == personaId)
            .Join(db.Pluses.AsNoTracking().Where(p => p.InstitucionId == inst), c => c.PlusId, p => p.Id, (c, p) => new { c, p })
            .OrderByDescending(x => x.c.VigenteDesde).ThenByDescending(x => x.c.Id)
            .ToListAsync(ct);
        return Results.Ok(lista.Select(x => Mapear(x.c, x.p)).ToList());
    }

    private static async Task<IResult> ProponerAsync(long personaId, AltaComponente cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        Gente360DbContext general, IContextoUsuario usuario, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;

        var errores = new Dictionary<string, string[]>();
        if (cuerpo.PlusId is null) errores["plusId"] = ["Indique el plus."];
        if (!TryDecimal2(cuerpo.Cantidad, CantidadMax, out var cantidad) || cantidad <= 0)
            errores["cantidad"] = ["La cantidad es obligatoria, mayor que cero, con punto decimal y hasta dos decimales."];
        decimal? monto = null;
        if (cuerpo.Monto is not null)
        {
            if (!TryDecimal2(cuerpo.Monto, MontoMax, out var m) || m < 0)
                errores["monto"] = ["El monto debe ser cero o mayor, con punto decimal y hasta dos decimales; om\u00edtalo si lo calcula la estructura salarial."];
            else monto = m;
        }
        var respaldo = ValidarRespaldo(cuerpo.Respaldo, errores);
        if (cuerpo.VigenteDesde is null) errores["vigenteDesde"] = ["Indique desde cu\u00e1ndo rige."];
        if (errores.Count > 0) return Results.ValidationProblem(errores);
        var desde = cuerpo.VigenteDesde!.Value;

        // Gente 360 (otro contexto) se lee antes de tocar planilla: una conexion a la vez.
        if (!await general.Personas.AsNoTracking().AnyAsync(x => x.Id == personaId && x.InstitucionId == inst, ct)) return Results.NotFound();

        var plus = await db.Pluses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == cuerpo.PlusId!.Value && x.InstitucionId == inst, ct);
        if (plus is null) return Results.NotFound();
        if (plus.Tipo == TipoPlus.Puntos)
            return Results.BadRequest(new
            {
                codigo = "plus_puntos_desde_carrera",
                mensaje = "Los pluses por puntos se pagan desde la carrera profesional; no se reconocen a la persona.",
            });
        if (!plus.Activo || plus.ConceptoId is null) return PlusSinConcepto();
        if (await ReglaSalarioGlobal.ChocaConGlobalAsync(db, inst, personaId, plus.ConceptoId.Value, desde, null, ct)) return ExcluidoGlobal();

        var x = new ComponentePersona
        {
            InstitucionId = inst, PersonaId = personaId, PlusId = plus.Id, Cantidad = cantidad, Monto = monto, Respaldo = respaldo!,
            VigenteDesde = desde, PropuestoPor = actor, PropuestoEn = AMicrosegundos(reloj.GetUtcNow()),
        };
        db.ComponentesPersona.Add(x);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (EsConflicto(ex))
        {
            return Results.Conflict(new
            {
                codigo = "propuesta_pendiente",
                mensaje = "La persona ya tiene una propuesta pendiente para este plus; resu\u00e9lvala antes de proponer otra.",
            });
        }
        await RegistrarAsync(bitacora, "planilla_componente_propuesta", x, ct);
        return Results.Created($"/planillas/personas/{personaId}/componentes", Mapear(x, plus));
    }

    /// <summary>Cierra la vigencia de un componente aprobado y abierto (nada se borra): <c>hasta</c> es EXCLUSIVO y posterior al inicio.</summary>
    private static async Task<IResult> CerrarAsync(long id, CierreComponente cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        IBitacoraServicio bitacora, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        if (cuerpo.Hasta is null) return Error("hasta", "Indique la fecha de cierre.");
        var x = await db.ComponentesPersona.AsTracking().FirstOrDefaultAsync(c => c.Id == id && c.InstitucionId == inst, ct);
        if (x is null) return Results.NotFound();
        if (x.Estado != EstadoPropuesta.Aprobado || x.VigenteHasta is not null)
            return Results.Conflict(new { codigo = "componente_no_cerrable", mensaje = "Solo se cierra un plus aprobado y con vigencia abierta." });
        if (cuerpo.Hasta.Value <= x.VigenteDesde) return Error("hasta", "El cierre debe ser posterior al inicio de la vigencia.");

        x.VigenteHasta = cuerpo.Hasta.Value;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (EsConflicto(ex))
        {
            return Results.Conflict(new { codigo = "componente_no_cerrable", mensaje = "No se pudo cerrar la vigencia del plus." });
        }
        var plus = await db.Pluses.AsNoTracking().FirstAsync(p => p.Id == x.PlusId && p.InstitucionId == inst, ct);
        await RegistrarAsync(bitacora, "planilla_componente_cerrada", x, ct);
        return Results.Ok(Mapear(x, plus));
    }
}
