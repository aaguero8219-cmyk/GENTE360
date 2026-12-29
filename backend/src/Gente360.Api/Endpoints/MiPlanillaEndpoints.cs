using Gente360.Api.Seguridad;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Seguridad;
using Microsoft.EntityFrameworkCore;
using static Gente360.Api.Endpoints.PlanillasInsumosComun;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Autoservicio de planilla (HU-PLA-10 y 11): la persona registra SU cuenta y SUS creditos fiscales. Exige modulo activo y
/// un usuario ligado a un funcionario con el vinculo confirmado por una custodia (R11); no exige planilla.ver ni acepta el
/// id de otra persona. Nada rige hasta que lo apruebe otra persona con planilla.revisar.
/// </summary>
public static class MiPlanillaEndpoints
{
    public sealed record DependienteDto(string Identificacion, string Nombre, string Tipo);

    public sealed record MiPlanilla(CuentaDto? CuentaVigente, CuentaDto? CuentaPendiente, CuentaDto? CuentaRechazada,
        IReadOnlyList<CreditoDto> Creditos, IReadOnlyList<DependienteDto> Dependientes);

    public sealed record AltaCuenta(string? Iban, string? Respaldo);

    public sealed record AltaCredito(string? Tipo, string? Identificacion, string? Respaldo, DateOnly? VigenteDesde);

    public sealed record CierreCredito(DateOnly? Hasta);

    private sealed record Titular(long Inst, long PersonaId, Usuario Actor);

    public static void MapMiPlanilla(this IEndpointRouteBuilder app)
    {
        // R11 (Inc 33.2): con persona ligada, el vinculo debe estar confirmado por una custodia de planilla.
        var g = app.MapGroup("/planillas/mi-planilla").RequireAuthorization().RequiereModulo(ModulosInstitucion.Planillas)
            .RequiereVinculoPersonaConfirmado();
        g.MapGet("/", ObtenerAsync);
        g.MapPost("/cuenta", RegistrarCuentaAsync);
        g.MapPost("/creditos", DeclararCreditoAsync);
        g.MapPost("/creditos/{id:long}/cerrar", CerrarCreditoAsync);
    }

    private static async Task<(Titular? Titular, IResult? Fallo)> TitularAsync(HttpContext http, IContextoInstitucion ctx, CancellationToken ct)
    {
        var actor = await ActorHelper.CargarAsync(http, ct);
        if (ctx.InstitucionId is not { } inst || actor is not { Activo: true } || actor.InstitucionId != inst)
            return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        if (actor.PersonaId is not { } persona)
            return (null, Results.Conflict(new { mensaje = "Su usuario no est\u00e1 ligado a un funcionario." }));
        // Defensa en profundidad: el mismo chequeo que el filtro del grupo (R11).
        return FiltroVinculoPersona.Confirmado(actor)
            ? (new Titular(inst, persona, actor), null)
            : (null, FiltroVinculoPersona.NoConfirmado());
    }

    private static async Task<IResult> ObtenerAsync(HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general, IReloj dia, CancellationToken ct)
    {
        var (t, fallo) = await TitularAsync(http, ctx, ct);
        if (t is null) return fallo!;
        var hoy = dia.HoyCR();
        var cuentas = await db.CuentasPago.AsNoTracking().Where(x => x.InstitucionId == t.Inst && x.PersonaId == t.PersonaId).OrderByDescending(x => x.Id).ToListAsync(ct);
        var creditos = await db.CreditosFiscales.AsNoTracking().Where(x => x.InstitucionId == t.Inst && x.PersonaId == t.PersonaId).OrderByDescending(x => x.Id).ToListAsync(ct);
        var dependientes = await DependientesAsync(general, t.Inst, [t.PersonaId], ct);

        // La cuenta aprobada hoy mismo tras otro cambio rige desde manana: se muestra la mas reciente aprobada.
        var vigente = cuentas.FirstOrDefault(x => x.Estado == EstadoPropuesta.Aprobado && (x.VigenteHasta is null || hoy < x.VigenteHasta) && x.VigenteDesde <= hoy)
            ?? cuentas.FirstOrDefault(x => x.Estado == EstadoPropuesta.Aprobado);
        var pendiente = cuentas.FirstOrDefault(x => x.Estado == EstadoPropuesta.Propuesto);
        // El rechazo se muestra mientras sea lo ultimo que ocurrio.
        var rechazada = cuentas.FirstOrDefault() is { Estado: EstadoPropuesta.Rechazado } u ? u : null;
        return Results.Ok(new MiPlanilla(vigente is null ? null : Mapear(vigente), pendiente is null ? null : Mapear(pendiente),
            rechazada is null ? null : Mapear(rechazada), creditos.Select(x => Mapear(x, dependientes)).ToList(),
            dependientes.Where(d => TipoDe(d) is not null).Select(d => new DependienteDto(d.NumeroIdentificacion, d.Nombre, TipoDe(d)!.Value.ToString())).ToList()));
    }

    private static async Task<IResult> RegistrarCuentaAsync(AltaCuenta cuerpo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db,
        IVerificadorStepUp stepUp, IProtectorCuentas protector, IBitacoraServicio bitacora, IReloj dia, TimeProvider reloj, CancellationToken ct)
    {
        var (t, fallo) = await TitularAsync(http, ctx, ct);
        if (t is null) return fallo!;
        var errores = new Dictionary<string, string[]>();
        var iban = Iban.Normalizar(cuerpo.Iban);
        if (!Iban.EsValido(iban)) errores["iban"] = ["La cuenta no es v\u00e1lida: escriba CR y los 20 d\u00edgitos de su cuenta IBAN."];
        var respaldo = ValidarRespaldo(cuerpo.Respaldo, errores);
        if (errores.Count > 0) return Results.ValidationProblem(errores);
        if (await stepUp.VerificarAsync(http, t.Actor, t.Inst, Entidad, t.PersonaId, ct) is { } rechazo) return rechazo;

        // Si hay una pendiente se sustituye: quien revisa detecta el cambio por la fecha de la propuesta.
        var x = await db.CuentasPago.FirstOrDefaultAsync(c => c.InstitucionId == t.Inst && c.PersonaId == t.PersonaId && c.Estado == EstadoPropuesta.Propuesto, ct);
        if (x is null) db.CuentasPago.Add(x = new CuentaPago { InstitucionId = t.Inst, PersonaId = t.PersonaId });
        x.IbanCifrado = protector.Cifrar(iban);
        x.Ultimos4 = iban[^4..];
        x.Respaldo = respaldo!;
        x.VigenteDesde = dia.HoyCR();
        x.PropuestoPor = t.Actor.Id;
        x.PropuestoEn = reloj.GetUtcNow();
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (EsConflicto(ex)) { return CambioSimultaneo(); }
        await RegistrarAsync(bitacora, "planilla_cuenta_propuesta", x, ct);
        return Results.Ok(Mapear(x));
    }

    private static async Task<IResult> DeclararCreditoAsync(AltaCredito cuerpo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db,
        Gente360DbContext general, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (t, fallo) = await TitularAsync(http, ctx, ct);
        if (t is null) return fallo!;
        var errores = new Dictionary<string, string[]>();
        TipoCreditoFiscal? tipo = cuerpo.Tipo is not null && Enum.GetNames<TipoCreditoFiscal>().Contains(cuerpo.Tipo, StringComparer.Ordinal)
            ? Enum.Parse<TipoCreditoFiscal>(cuerpo.Tipo) : null;
        if (tipo is null) errores["tipo"] = ["El cr\u00e9dito debe ser por Hijo o por Conyuge."];
        var respaldo = ValidarRespaldo(cuerpo.Respaldo, errores);
        if (cuerpo.VigenteDesde is null) errores["vigenteDesde"] = ["Indique desde cu\u00e1ndo solicita el cr\u00e9dito."];
        var identificacion = CreditoFiscal.NormalizarIdentificacion(cuerpo.Identificacion);
        var dependiente = (await DependientesAsync(general, t.Inst, [t.PersonaId], ct))
            .FirstOrDefault(d => identificacion.Length > 0 && CreditoFiscal.NormalizarIdentificacion(d.NumeroIdentificacion) == identificacion);
        if (dependiente is null) errores["identificacion"] = ["Elija un dependiente registrado en su expediente."];
        else if (tipo is not null && TipoDe(dependiente) != tipo) errores["tipo"] = ["El tipo de cr\u00e9dito no coincide con el parentesco registrado."];
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        var x = await db.CreditosFiscales.FirstOrDefaultAsync(c => c.InstitucionId == t.Inst && c.PersonaId == t.PersonaId
            && c.DependienteIdentificacion == identificacion && c.Estado == EstadoPropuesta.Propuesto, ct);
        if (x is null) db.CreditosFiscales.Add(x = new CreditoFiscal { InstitucionId = t.Inst, PersonaId = t.PersonaId, DependienteIdentificacion = identificacion });
        x.Tipo = tipo!.Value;
        x.Respaldo = respaldo!;
        x.VigenteDesde = cuerpo.VigenteDesde!.Value;
        x.PropuestoPor = t.Actor.Id;
        x.PropuestoEn = reloj.GetUtcNow();
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (EsConflicto(ex)) { return CambioSimultaneo(); }
        await RegistrarAsync(bitacora, "planilla_credito_propuesta", x, ct);
        return Results.Ok(Mapear(x, [dependiente!]));
    }

    /// <summary>Renunciar a un credito no requiere aprobacion: solo cierra su vigencia, de hoy en adelante.</summary>
    private static async Task<IResult> CerrarCreditoAsync(long id, CierreCredito cuerpo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db,
        Gente360DbContext general, IBitacoraServicio bitacora, IReloj dia, CancellationToken ct)
    {
        var (t, fallo) = await TitularAsync(http, ctx, ct);
        if (t is null) return fallo!;
        var x = await db.CreditosFiscales.FirstOrDefaultAsync(c => c.Id == id && c.InstitucionId == t.Inst && c.PersonaId == t.PersonaId, ct);
        if (x is null) return Results.NotFound();
        if (x.Estado != EstadoPropuesta.Aprobado || x.VigenteHasta is not null)
            return Results.Conflict(new { mensaje = "Solo se puede cerrar un cr\u00e9dito aprobado y abierto." });
        if (cuerpo.Hasta is not { } hasta || hasta < dia.HoyCR() || hasta <= x.VigenteDesde)
            return Error("hasta", "Indique una fecha de hoy en adelante y posterior al inicio del cr\u00e9dito.");
        x.VigenteHasta = hasta;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (EsConflicto(ex)) { return CambioSimultaneo(); }
        await RegistrarAsync(bitacora, "planilla_credito_cerrada", x, ct);
        return Results.Ok(Mapear(x, await DependientesAsync(general, t.Inst, [t.PersonaId], ct)));
    }

    private static TipoCreditoFiscal? TipoDe(DependienteFamiliar d) => d.Parentesco switch
    {
        Parentesco.Hijo => TipoCreditoFiscal.Hijo,
        Parentesco.Conyuge => TipoCreditoFiscal.Conyuge,
        _ => null,
    };

    private static IResult CambioSimultaneo() =>
        Results.Conflict(new { mensaje = "La solicitud cambi\u00f3 al mismo tiempo; vuelva a consultar la p\u00e1gina." });
}
