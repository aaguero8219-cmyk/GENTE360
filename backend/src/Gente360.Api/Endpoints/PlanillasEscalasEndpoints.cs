using System.Globalization;
using System.Text.Json;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.AumentoEscala;
using Gente360.Infraestructura.Planillas.Escala;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Api.Endpoints;

/// <summary>
/// Escalas salariales (Inc 32, spec 5.5). Se monta DENTRO del grupo /planillas (autenticacion -> modulo activo -> planilla.ver).
/// Ver: planilla.configurar o planilla.revisar. Armar, corregir, enviar y anular: planilla.configurar. Aprobar y rechazar:
/// planilla.revisar + step-up, y nunca quien armo ni quien envio (403 misma_persona; la BD lo repite con un CHECK). Las
/// lineas retiradas (RetiradaEn) no son parte de la escala: no se listan, no se validan y ajustarlas responde 404.
/// Errores de negocio: 409 { codigo, mensaje }. La bitacora va DESPUES del commit, con ids y numero, nunca montos.
/// </summary>
public static class PlanillasEscalasEndpoints
{
    private const string Entidad = "escala_salarial";

    public sealed record AjusteLinea(decimal? MontoBase, decimal? MontoGlobal);
    public sealed record MotivoRechazo(string? Motivo);

    public sealed record LineaDto(long Id, long CategoriaSalarialId, string Codigo, bool Profesional, string Tipo,
        decimal? MontoBaseAnterior, decimal? MontoGlobalAnterior, decimal? MontoBase, decimal? MontoGlobal, bool AjustadaAMano);

    public sealed record EscalaResumen(long Id, int Numero, string Estado, DateOnly? FechaAplicacion, bool AplicaSalarioGlobal, int Lineas,
        long CreadaPor, long? EnviadaPor);

    public sealed record EscalaDetalle(long Id, int Numero, string Estado, DateOnly? FechaAplicacion, bool AplicaSalarioGlobal,
        string? TipoAumentoProfesional, decimal? ValorAumentoProfesional, string? TipoAumentoNoProfesional, decimal? ValorAumentoNoProfesional,
        long? EscalaBaseId, string? Resolucion, string? Observacion, string? MotivoRechazo,
        long CreadaPor, DateTimeOffset CreadaEn, long? EnviadaPor, DateTimeOffset? EnviadaEn,
        long? ResueltaPor, DateTimeOffset? ResueltaEn, long? AnuladaPor, DateTimeOffset? AnuladaEn, IReadOnlyList<LineaDto> Lineas);

    public sealed record MontoVigenteDto(long CategoriaSalarialId, string Codigo, decimal Monto, string Tipo, int EscalaNumero);

    // Inc 38: acciones de personal de la escala (montos como texto "0.00").
    public sealed record AvanceAccionesDto(int Generadas, int PendientesEnviar, int EnFirma, int PendientesAplicar, int Aplicadas, int Anuladas);
    public sealed record AccionEscalaDto(long AccionId, long PersonaId, string Persona, long NombramientoId, string Clase, string Resultado,
        string EstadoAccion, string EsquemaAnterior, string EsquemaNuevo, string MontoAnterior, string MontoNuevo, string? CompuestoAnterior,
        string? CompuestoProyectado, string? MontoGlobalCategoria, DateOnly RigeDesde, DateTimeOffset? AplicadoEn, DateTimeOffset? AnuladoEn, string? Motivo,
        string? MotivoAnulacion = null);
    public sealed record NoGeneradaDto(long PersonaId, string Persona, long NombramientoId, string Motivo, string Mensaje);
    public sealed record AccionesEscalaDto(long EscalaId, int Numero, bool Generable, AvanceAccionesDto Avance,
        IReadOnlyList<AccionEscalaDto> Acciones, IReadOnlyList<NoGeneradaDto> NoGeneradas);
    /// <summary>
    /// Resultado de "Generar acciones". <c>Fallidas</c>/<c>PersonasFallidas</c>: personas cuya accion rechazo la base al generarla
    /// (motivo <c>error_al_generar</c>; ya cuentan dentro de <c>NoGeneradas</c>). Sin montos.
    /// </summary>
    public sealed record GeneracionDto(int Generadas, int YaExistian, int NoGeneradas, int Fallidas, IReadOnlyList<NoGeneradaDto> PersonasFallidas);

    public static void MapPlanillasEscalas(this RouteGroupBuilder planillas)
    {
        var ver = planillas.MapGroup("").RequiereConfigurarORevisar();
        ver.MapGet("/escalas", ListarAsync);
        ver.MapGet("/escalas/vigente", VigenteAsync);
        ver.MapGet("/escalas/{id:long}", ObtenerAsync);

        var configurar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "configurar");
        configurar.MapPost("/escalas", CrearAsync);
        configurar.MapPut("/escalas/{id:long}", EditarAsync);
        configurar.MapPut("/escalas/{id:long}/lineas/{lineaId:long}", AjustarLineaAsync);
        configurar.MapPost("/escalas/{id:long}/enviar", EnviarAsync);
        configurar.MapPost("/escalas/{id:long}/anular", AnularAsync);

        var revisar = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "revisar");
        revisar.MapPost("/escalas/{id:long}/aprobar", AprobarAsync);
        revisar.MapPost("/escalas/{id:long}/rechazar", RechazarAsync);

        // Inc 38: la pestana de acciones solo exige planilla.ver (el del grupo /planillas); generar, planilla.calcular.
        planillas.MapGet("/escalas/{id:long}/acciones", AccionesAsync);
        var calcular = planillas.MapGroup("").RequierePermiso(RecursosReservados.Planilla, "calcular");
        calcular.MapPost("/escalas/{id:long}/acciones/generar", GenerarAccionesAsync);
    }

    /// <summary>Filtro: planilla.configurar O planilla.revisar (ninguno de los dos da 403). No ensancha a planilla.ver.</summary>
    private static RouteGroupBuilder RequiereConfigurarORevisar(this RouteGroupBuilder g) =>
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var actor = await ActorHelper.CargarAsync(http, http.RequestAborted);
            var aut = http.RequestServices.GetRequiredService<IAutorizacion>();
            var puede = actor is { InstitucionId: not null }
                && (aut.Puede(actor, RecursosReservados.Planilla, "configurar") || aut.Puede(actor, RecursosReservados.Planilla, "revisar"));
            return puede ? await next(ctx) : Results.StatusCode(StatusCodes.Status403Forbidden);
        });

    // ---------------------------------------------------------------- lectura

    private static async Task<IResult> ListarAsync(IContextoInstitucion ctx, PlanillasDbContext db, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var escalas = await db.EscalasSalariales.AsNoTracking().Where(e => e.InstitucionId == inst)
            .OrderByDescending(e => e.Numero).ToListAsync(ct);
        var cuentas = await db.LineasEscalaSalarial.AsNoTracking().Where(l => l.InstitucionId == inst && l.RetiradaEn == null)
            .GroupBy(l => l.EscalaId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return Results.Ok(escalas.Select(e => new EscalaResumen(e.Id, e.Numero, e.Estado.ToString(), e.FechaAplicacion, e.AplicaSalarioGlobal,
            cuentas.GetValueOrDefault(e.Id), e.CreadaPor, e.EnviadaPor)));
    }

    private static async Task<IResult> ObtenerAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        CancellationToken ct)
    {
        var d = await DetalleAsync(id, ctx.InstitucionId!.Value, db, general, ct);
        return d is null ? Results.NotFound() : Results.Ok(d);
    }

    /// <summary>Monto por categoria de la escala aprobada vigente a la fecha (por omision hoy en CR); lista vacia si no hay.</summary>
    private static async Task<IResult> VigenteAsync(DateOnly? fecha, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IReloj reloj, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var dia = fecha ?? reloj.HoyCR();
        var escala = await db.EscalasSalariales.AsNoTracking()
            .Where(e => e.InstitucionId == inst && e.Estado == EstadoEscala.Aprobada && e.FechaAplicacion != null && e.FechaAplicacion <= dia)
            .OrderByDescending(e => e.FechaAplicacion).FirstOrDefaultAsync(ct);
        if (escala is null) return Results.Ok(Array.Empty<MontoVigenteDto>());
        var lineas = await db.LineasEscalaSalarial.AsNoTracking()
            .Where(l => l.InstitucionId == inst && l.EscalaId == escala.Id && l.RetiradaEn == null).ToListAsync(ct);
        var codigos = await CodigosAsync(general, inst, ct);
        return Results.Ok(lineas
            .Select(l => (L: l, Monto: l.Tipo == TipoCategoriaSalarial.Global ? l.MontoGlobal : l.MontoBase))
            .Where(x => x.Monto is not null)
            .OrderBy(x => codigos.GetValueOrDefault(x.L.CategoriaSalarialId, ""), StringComparer.Ordinal)
            .Select(x => new MontoVigenteDto(x.L.CategoriaSalarialId, codigos.GetValueOrDefault(x.L.CategoriaSalarialId, ""), x.Monto!.Value,
                x.L.Tipo.ToString(), escala.Numero)));
    }

    // ---------------------------------------------------------------- armado

    private static async Task<IResult> CrearAsync(ArmadoEscala cuerpo, IContextoInstitucion ctx, IContextoUsuario usuario, ArmadorEscalaSalarial armador,
        PlanillasDbContext db, Gente360DbContext general, IBitacoraServicio bitacora, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (Negativos(cuerpo) is { } invalido) return invalido;

        EscalaSalarial escala;
        try { escala = await armador.ArmarAsync(inst, cuerpo, actor, ct); }
        catch (ReglaEscalaException ex) { return Regla(ex); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflicto("escala_abierta", "Ya existe una escala abierta (en borrador o por aprobar). Resu\u00e9lvala o an\u00falela antes de armar otra.");
        }

        await bitacora.Registrar("escala_salarial_creada", Entidad, Id(escala.Id), Json(escala), ct);
        var detalle = await DetalleAsync(escala.Id, inst, db, general, ct);
        return Results.Created($"/planillas/escalas/{escala.Id}", detalle);
    }

    private static async Task<IResult> EditarAsync(long id, ArmadoEscala cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        Gente360DbContext general, ArmadorEscalaSalarial armador, IBitacoraServicio bitacora, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var escala = await db.EscalasSalariales.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.InstitucionId == inst, ct);
        if (escala is null) return Results.NotFound();
        if (escala.Estado != EstadoEscala.Borrador) return Inmutable();
        if (Negativos(cuerpo) is { } invalido) return invalido;

        try { await armador.ActualizarEncabezadoAsync(escala, cuerpo, ct); }
        catch (ReglaEscalaException ex) when (ex.Codigo == "escala_no_borrador") { return Inmutable(); }
        catch (ReglaEscalaException ex) { return Regla(ex); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.CheckViolation }) { return Inmutable(); }

        await bitacora.Registrar("escala_salarial_editada", Entidad, Id(id), Json(escala), ct);
        return Results.Ok(await DetalleAsync(id, inst, db, general, ct));
    }

    /// <summary>Corrige a mano el monto de una linea en borrador; la marca ajustada para que un recalculo no la pise. Linea retirada: 404.</summary>
    private static async Task<IResult> AjustarLineaAsync(long id, long lineaId, AjusteLinea cuerpo, IContextoInstitucion ctx, PlanillasDbContext db,
        Gente360DbContext general, IBitacoraServicio bitacora, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var previa = await db.EscalasSalariales.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.InstitucionId == inst, ct);
        if (previa is null) return Results.NotFound();
        var tipo = await db.LineasEscalaSalarial.AsNoTracking()
            .Where(l => l.Id == lineaId && l.EscalaId == id && l.InstitucionId == inst && l.RetiradaEn == null)
            .Select(l => (TipoCategoriaSalarial?)l.Tipo).FirstOrDefaultAsync(ct);
        if (tipo is null) return Results.NotFound();
        if (previa.Estado != EstadoEscala.Borrador) return Inmutable();

        var errores = new Dictionary<string, string[]>();
        if (cuerpo.MontoBase is not > 0) errores["montoBase"] = ["El monto base es obligatorio y debe ser mayor que cero."];
        if (tipo == TipoCategoriaSalarial.Global && cuerpo.MontoGlobal is not > 0)
            errores["montoGlobal"] = ["El monto global es obligatorio y debe ser mayor que cero en una categor\u00eda global."];
        else if (tipo == TipoCategoriaSalarial.BaseMasPluses && cuerpo.MontoGlobal is not null and not > 0)
            errores["montoGlobal"] = ["El monto global, si se indica, debe ser mayor que cero."];
        if (errores.Count > 0) return Results.ValidationProblem(errores);

        long categoriaId;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var escala = await BloquearAsync(db, id, inst, ct);
            if (escala is null) return Results.NotFound();
            if (escala.Estado != EstadoEscala.Borrador) return Inmutable();
            var linea = await db.LineasEscalaSalarial.AsTracking()
                .FirstOrDefaultAsync(l => l.Id == lineaId && l.EscalaId == id && l.InstitucionId == inst && l.RetiradaEn == null, ct);
            if (linea is null) return Results.NotFound();
            linea.MontoBase = Redondear(cuerpo.MontoBase!.Value);
            linea.MontoGlobal = cuerpo.MontoGlobal is { } mg ? Redondear(mg) : null;
            linea.AjustadaAMano = true;
            categoriaId = linea.CategoriaSalarialId;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.CheckViolation }) { return Inmutable(); }

        await bitacora.Registrar("escala_salarial_linea_ajustada", Entidad, Id(id),
            JsonSerializer.Serialize(new { escalaId = id, numero = previa.Numero, categoriaId }), ct);
        return Results.Ok(await DetalleAsync(id, inst, db, general, ct));
    }

    // ---------------------------------------------------------------- ciclo

    private static async Task<IResult> EnviarAsync(long id, IContextoInstitucion ctx, IContextoUsuario usuario, PlanillasDbContext db,
        Gente360DbContext general, IFuenteInsumos insumos, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var previa = await db.EscalasSalariales.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.InstitucionId == inst, ct);
        if (previa is null) return Results.NotFound();
        var codigos = await CodigosAsync(general, inst, ct);
        var conPersonas = await CategoriasConPersonasAsync(insumos, inst, previa, ct);

        EscalaSalarial escala;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearAsync(db, id, inst, ct);
            if (bloqueada is null) return Results.NotFound();
            escala = bloqueada;
            if (escala.Estado != EstadoEscala.Borrador)
                return Conflicto("escala_no_borrador", "Solo se puede enviar una escala que est\u00e9 en borrador.");
            if (escala.FechaAplicacion is null)
                return Conflicto("fecha_requerida", "Indique la fecha de aplicaci\u00f3n antes de enviar la escala.");
            if (escala.FechaAplicacion != previa.FechaAplicacion || escala.AplicaSalarioGlobal != previa.AplicaSalarioGlobal)
                return Conflicto("escala_modificada", "La escala cambi\u00f3 mientras se enviaba; vuelva a intentarlo.");
            if (await Validar(db, escala, inst, codigos, conPersonas, ct) is { } error) return error;

            escala.Estado = EstadoEscala.PorAprobar;
            escala.EnviadaPor = actor;
            escala.EnviadaEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg) { return PorPostgres(pg, ex); }

        await bitacora.Registrar("escala_salarial_enviada", Entidad, Id(id), Json(escala), ct);
        return Results.Ok(await DetalleAsync(id, inst, db, general, ct));
    }

    private static Task<IResult> AprobarAsync(long id, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IFuenteInsumos insumos, IVerificadorStepUp stepUp, IBitacoraServicio bitacora, TimeProvider reloj, IReloj dia, CopiadorEscalaCatalogo copiador,
        IGeneradorAccionesEscala generador, ILoggerFactory logs, CancellationToken ct) =>
        ResolverAsync(true, id, null, http, ctx, db, general, insumos, stepUp, bitacora, reloj, dia, copiador, generador, logs, ct);

    private static Task<IResult> RechazarAsync(long id, MotivoRechazo? cuerpo, HttpContext http, IContextoInstitucion ctx, PlanillasDbContext db,
        Gente360DbContext general, IFuenteInsumos insumos, IVerificadorStepUp stepUp, IBitacoraServicio bitacora, TimeProvider reloj, IReloj dia,
        CopiadorEscalaCatalogo copiador, IGeneradorAccionesEscala generador, ILoggerFactory logs, CancellationToken ct) =>
        ResolverAsync(false, id, cuerpo, http, ctx, db, general, insumos, stepUp, bitacora, reloj, dia, copiador, generador, logs, ct);

    /// <summary>
    /// Aprobar o rechazar: elegibilidad (404, 409, 403 misma_persona) -> motivo (rechazo) -> step-up -> transaccion con la fila
    /// bloqueada FOR UPDATE donde se REPITE la elegibilidad y, al aprobar, la fecha estrictamente posterior y los montos. Tras el commit:
    /// bitacora y, si se aprobo, copia al catalogo (su fallo solo se registra: la aprobacion se mantiene y el worker reintenta) y,
    /// si no es la escala inicial, genera las acciones de personal (Inc 38, §7.3; su fallo solo se registra: la aprobacion se
    /// mantiene y la pantalla ofrece «Generar acciones»).
    /// </summary>
    private static async Task<IResult> ResolverAsync(bool aprobar, long id, MotivoRechazo? cuerpo, HttpContext http, IContextoInstitucion ctx,
        PlanillasDbContext db, Gente360DbContext general, IFuenteInsumos insumos, IVerificadorStepUp stepUp, IBitacoraServicio bitacora,
        TimeProvider reloj, IReloj dia, CopiadorEscalaCatalogo copiador, IGeneradorAccionesEscala generador, ILoggerFactory logs,
        CancellationToken ct)
    {
        if (await ActorHelper.CargarAsync(http, ct) is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var previa = await db.EscalasSalariales.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.InstitucionId == inst, ct);
        if (Resoluble(previa, actor.Id) is { } invalida) return invalida;

        var motivo = cuerpo?.Motivo?.Trim();
        if (!aprobar && (string.IsNullOrEmpty(motivo) || motivo.Length > 1000))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["motivo"] = ["El motivo es obligatorio (m\u00e1ximo 1000 caracteres)."] });
        if (await stepUp.VerificarAsync(http, actor, inst, Entidad, id, ct) is { } errStepUp) return errStepUp;

        var codigos = aprobar ? await CodigosAsync(general, inst, ct) : [];
        var conPersonas = aprobar ? await CategoriasConPersonasAsync(insumos, inst, previa!, ct) : new HashSet<long>();
        EscalaSalarial escala;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearAsync(db, id, inst, ct);
            if (Resoluble(bloqueada, actor.Id) is { } ya) return ya;
            escala = bloqueada!;
            if (aprobar)
            {
                if (await Validar(db, escala, inst, codigos, conPersonas, ct) is { } error) return error;
                escala.Estado = EstadoEscala.Aprobada;
            }
            else
            {
                escala.Estado = EstadoEscala.Rechazada;
                escala.MotivoRechazo = motivo;
            }
            escala.ResueltaPor = actor.Id;
            escala.ResueltaEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg) { return PorPostgres(pg, ex); }

        await bitacora.Registrar(aprobar ? "escala_salarial_aprobada" : "escala_salarial_rechazada", Entidad, Id(id), Json(escala), ct);
        if (aprobar)
        {
            try { await copiador.CopiarVigenteAsync(inst, dia.HoyCR(), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logs.CreateLogger("PlanillasEscalas").LogError(ex,
                    "La escala {Escala} se aprob\u00f3 pero no se pudo copiar al cat\u00e1logo; el proceso diario lo reintenta.", id);
            }
            if (escala.EscalaBaseId is not null)
            {
                ResultadoGeneracion? r = null;
                try { r = await generador.GenerarAsync(inst, id, actor.Id, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logs.CreateLogger("PlanillasEscalas").LogError(ex,
                        "La escala {Escala} se aprob\u00f3 pero no se pudieron generar sus acciones de personal; se generan con \u00abGenerar acciones\u00bb.", id);
                }
                if (r is not null)
                {
                    AvisarFallidas(logs, escala.Id, r, automatica: true);
                    await RegistrarGeneradasSinFallarAsync(bitacora, logs, escala.Id, escala.Numero, r, ct);
                }
            }
        }
        return Results.Ok(await DetalleAsync(id, inst, db, general, ct));
    }

    /// <summary>Anular: cualquiera con planilla.configurar (incluido quien armo) mientras la escala siga en Borrador o PorAprobar.</summary>
    private static async Task<IResult> AnularAsync(long id, IContextoInstitucion ctx, IContextoUsuario usuario, PlanillasDbContext db,
        Gente360DbContext general, IBitacoraServicio bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        if (!await db.EscalasSalariales.AsNoTracking().AnyAsync(e => e.Id == id && e.InstitucionId == inst, ct)) return Results.NotFound();

        EscalaSalarial escala;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var bloqueada = await BloquearAsync(db, id, inst, ct);
            if (bloqueada is null) return Results.NotFound();
            escala = bloqueada;
            if (escala.Estado is not (EstadoEscala.Borrador or EstadoEscala.PorAprobar)) return Inmutable();
            escala.Estado = EstadoEscala.Anulada;
            escala.AnuladaPor = actor;
            escala.AnuladaEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg) { return PorPostgres(pg, ex); }

        await bitacora.Registrar("escala_salarial_anulada", Entidad, Id(id), Json(escala), ct);
        return Results.Ok(await DetalleAsync(id, inst, db, general, ct));
    }

    // ---------------------------------------------------------------- acciones de personal (Inc 38)

    /// <summary>
    /// Pestana de acciones de la escala: avance, una fila por accion generada (con sus montos) y las no generadas con su motivo
    /// (sin montos). Solo lectura, sin bitacora. Lee Gente 360 y planillas por separado, sin transacciones.
    /// </summary>
    private static async Task<IResult> AccionesAsync(long id, IContextoInstitucion ctx, PlanillasDbContext db, Gente360DbContext general,
        IGeneradorAccionesEscala generador, CancellationToken ct)
    {
        var inst = ctx.InstitucionId!.Value;
        var escala = await db.EscalasSalariales.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.InstitucionId == inst, ct);
        if (escala is null) return Results.NotFound();
        var filas = await db.SalariosReconocidos.AsNoTracking()
            .Where(r => r.InstitucionId == inst && r.EscalaId == id).ToListAsync(ct);
        var generable = escala is { Estado: EstadoEscala.Aprobada, EscalaBaseId: not null };
        IReadOnlyList<EvaluacionNombramiento> evaluadas = [];
        if (generable)
        {
            try { evaluadas = await generador.EvaluarAsync(inst, id, ct); }
            catch (EscalaNoGenerableException) { evaluadas = []; }
        }

        var accionIds = filas.Select(f => f.AccionId).ToList();
        var solicitudes = accionIds.Count == 0
            ? []
            : await general.SolicitudesAccionPersonal.AsNoTracking()
                .Where(s => s.InstitucionId == inst && accionIds.Contains(s.Id))
                .Select(s => new { s.Id, s.Estado, s.MotivoRechazo, s.TipoAccionPersonalId })
                .ToListAsync(ct);
        var porAccion = solicitudes.ToDictionary(s => s.Id);
        var tipoIds = solicitudes.Select(s => s.TipoAccionPersonalId).Distinct().ToList();
        var clases = tipoIds.Count == 0
            ? []
            : await general.TiposAccionPersonal.AsNoTracking()
                .Where(t => t.InstitucionId == inst && tipoIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Clase, ct);
        var personaIds = filas.Select(f => f.PersonaId).Distinct().ToList();
        var nombres = personaIds.Count == 0
            ? []
            : (await general.Personas.AsNoTracking()
                    .Where(p => p.InstitucionId == inst && personaIds.Contains(p.Id))
                    .Select(p => new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido })
                    .ToListAsync(ct))
                .ToDictionary(p => p.Id, p => string.Join(' ', new[] { p.Nombre, p.PrimerApellido, p.SegundoApellido }
                    .Where(x => !string.IsNullOrWhiteSpace(x))));

        // Avance: cada fila cae en exactamente un balde. Generadas = PendientesEnviar + EnFirma + PendientesAplicar + Aplicadas (las
        // anuladas no cuentan como generadas). Rechazar o cancelar la accion anula su fila en la misma transaccion; una fila viva cuya
        // accion ya termino (Rechazada, Cancelada) o no se encuentra es un dato inesperado y se cuenta como anulada, no se pierde.
        int pendientesEnviar = 0, enFirma = 0, pendientesAplicar = 0, aplicadas = 0, anuladas = 0;
        var acciones = new List<AccionEscalaDto>(filas.Count);
        foreach (var f in filas)
        {
            var s = porAccion.GetValueOrDefault(f.AccionId);
            if (f.AnuladoEn is not null) anuladas++;
            else if (f.AplicadoEn is not null) aplicadas++;
            else switch (s?.Estado)
            {
                case EstadoSolicitudAccion.PendienteEnviar: pendientesEnviar++; break;
                case EstadoSolicitudAccion.Solicitada or EstadoSolicitudAccion.EnAprobacion or EstadoSolicitudAccion.EnFirma: enFirma++; break;
                case EstadoSolicitudAccion.FirmadaPendienteAplicar or EstadoSolicitudAccion.Aprobada: pendientesAplicar++; break;
                default: anuladas++; break; // Rechazada, Cancelada o sin accion
            }
            acciones.Add(new AccionEscalaDto(f.AccionId, f.PersonaId, nombres.GetValueOrDefault(f.PersonaId, ""), f.NombramientoId,
                s is not null && clases.TryGetValue(s.TipoAccionPersonalId, out var clase) ? clase.ToString() : "",
                f.Resultado.ToString(), s?.Estado.ToString() ?? "", f.EsquemaAnterior.ToString(), f.EsquemaNuevo.ToString(),
                Dinero(f.MontoAnterior), Dinero(f.MontoNuevo), DineroONulo(f.CompuestoAnterior), DineroONulo(f.CompuestoProyectado),
                DineroONulo(f.MontoGlobalCategoria), f.RigeDesde, f.AplicadoEn, f.AnuladoEn, s?.MotivoRechazo, f.MotivoAnulacion));
        }

        var noGeneradas = evaluadas.Where(e => e.Motivo is not null)
            .Select(e => new NoGeneradaDto(e.PersonaId, e.Persona, e.NombramientoId, MotivosNoGenerada.Codigo(e.Motivo!.Value),
                MotivosNoGenerada.Mensaje(e.Motivo.Value)))
            .ToList();
        return Results.Ok(new AccionesEscalaDto(escala.Id, escala.Numero, generable,
            new AvanceAccionesDto(pendientesEnviar + enFirma + pendientesAplicar + aplicadas, pendientesEnviar, enFirma, pendientesAplicar,
                aplicadas, anuladas),
            [.. acciones.OrderBy(a => a.Persona, StringComparer.Ordinal).ThenBy(a => a.NombramientoId).ThenBy(a => a.AccionId)],
            noGeneradas));
    }

    /// <summary>«Generar acciones» (planilla.calcular): crea solo las que faltan. Escala inicial o no aprobada: 409 { codigo, mensaje }.</summary>
    private static async Task<IResult> GenerarAccionesAsync(long id, IContextoInstitucion ctx, IContextoUsuario usuario, PlanillasDbContext db,
        IGeneradorAccionesEscala generador, IBitacoraServicio bitacora, ILoggerFactory logs, CancellationToken ct)
    {
        if (usuario.UsuarioId is not { } actor) return Results.StatusCode(StatusCodes.Status403Forbidden);
        var inst = ctx.InstitucionId!.Value;
        var escala = await db.EscalasSalariales.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.InstitucionId == inst, ct);
        if (escala is null) return Results.NotFound();

        ResultadoGeneracion r;
        try { r = await generador.GenerarAsync(inst, id, actor, ct); }
        catch (EscalaNoGenerableException ex) { return Conflicto(ex.Codigo, ex.Message); }

        AvisarFallidas(logs, escala.Id, r, automatica: false);
        await RegistrarGeneradasSinFallarAsync(bitacora, logs, escala.Id, escala.Numero, r, ct);
        var fallidas = Fallidas(r)
            .Select(e => new NoGeneradaDto(e.PersonaId, e.Persona, e.NombramientoId, MotivosNoGenerada.Codigo(MotivoNoGenerada.ErrorAlGenerar),
                MotivosNoGenerada.Mensaje(MotivoNoGenerada.ErrorAlGenerar)))
            .ToList();
        return Results.Ok(new GeneracionDto(r.Generadas, r.YaExistian, r.NoGeneradas.Count, fallidas.Count, fallidas));
    }

    /// <summary>Las no generadas porque la base rechazo su accion al generarla (se revirtio solo la suya).</summary>
    private static List<EvaluacionNombramiento> Fallidas(ResultadoGeneracion r) =>
        [.. r.NoGeneradas.Where(e => e.Motivo == MotivoNoGenerada.ErrorAlGenerar)];

    /// <summary>
    /// Bitacora (y con ella el aviso) de una generacion YA confirmada: si falla, se registra en el log (solo ids) y la respuesta sigue
    /// siendo la normal, para no convertir en 500 una generacion que si ocurrio.
    /// </summary>
    private static async Task RegistrarGeneradasSinFallarAsync(IBitacoraServicio bitacora, ILoggerFactory logs, long escalaId, int numero,
        ResultadoGeneracion r, CancellationToken ct)
    {
        try { await RegistrarGeneradasAsync(bitacora, escalaId, numero, r, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logs.CreateLogger("PlanillasEscalas").LogError(ex,
                "Se generaron {Cantidad} acciones de la escala {Escala} pero no se pudo registrar la bit\u00e1cora (sin aviso).", r.Generadas, escalaId);
        }
    }

    /// <summary>
    /// Bitacora de una generacion, sin montos. Con acciones nuevas: <c>escala_acciones_generadas</c> (alimenta el aviso
    /// acciones_pendientes_enviar_firmar) con la cantidad y las fallidas. Sin nuevas pero con fallidas: <c>escala_acciones_con_error</c>
    /// (no dispara aviso de pendientes). Las fallidas van solo con ids de persona y nombramiento.
    /// </summary>
    private static async Task RegistrarGeneradasAsync(IBitacoraServicio bitacora, long escalaId, int numero, ResultadoGeneracion r, CancellationToken ct)
    {
        var fallidas = Fallidas(r);
        var personasFallidas = fallidas.Select(e => new { personaId = e.PersonaId, nombramientoId = e.NombramientoId }).ToList();
        if (r.Generadas > 0)
            await bitacora.Registrar("escala_acciones_generadas", Entidad, Id(escalaId),
                JsonSerializer.Serialize(new { escalaId, numero, cantidad = r.Generadas, fallidas = fallidas.Count, personasFallidas }), ct);
        else if (fallidas.Count > 0)
            await bitacora.Registrar("escala_acciones_con_error", Entidad, Id(escalaId),
                JsonSerializer.Serialize(new { escalaId, numero, fallidas = fallidas.Count, personasFallidas }), ct);
    }

    /// <summary>Aviso en el log (solo ids y conteo) de las personas que la base rechazo al generar; nunca se descarta en silencio.</summary>
    private static void AvisarFallidas(ILoggerFactory logs, long escalaId, ResultadoGeneracion r, bool automatica)
    {
        var fallidas = Fallidas(r);
        if (fallidas.Count == 0) return;
        logs.CreateLogger("PlanillasEscalas").LogWarning(
            "En la generacion {Origen} de la escala {Escala} no se pudieron generar {Fallidas} acciones de personal (error_al_generar); " +
            "personas {Personas}. Se reintentan con \u00abGenerar acciones\u00bb.",
            automatica ? "automatica al aprobar" : "manual", escalaId, fallidas.Count,
            string.Join(",", fallidas.Select(e => e.PersonaId.ToString(CultureInfo.InvariantCulture))));
    }

    private static string Dinero(decimal m) => m.ToString("0.00", CultureInfo.InvariantCulture);

    private static string? DineroONulo(decimal? m) => m is { } v ? Dinero(v) : null;

    // ---------------------------------------------------------------- reglas y apoyo

    /// <summary>404 si no existe en esta institucion, 409 si ya no esta por aprobar, 403 misma_persona si resuelve quien armo o envio.</summary>
    private static IResult? Resoluble(EscalaSalarial? e, long actor)
    {
        if (e is null) return Results.NotFound();
        if (e.Estado != EstadoEscala.PorAprobar)
            return Conflicto("escala_no_pendiente", "La escala ya no est\u00e1 pendiente de aprobaci\u00f3n.");
        if (e.CreadaPor == actor || e.EnviadaPor == actor)
            return Results.Json(new { codigo = "misma_persona", mensaje = "Quien arm\u00f3 o envi\u00f3 la escala no puede aprobarla ni rechazarla: debe resolverla otra persona." },
                statusCode: StatusCodes.Status403Forbidden);
        return null;
    }

    /// <summary>Montos obligatorios en las lineas vigentes de la escala (no retiradas) y fecha estrictamente posterior a toda aprobada.</summary>
    private static async Task<IResult?> Validar(PlanillasDbContext db, EscalaSalarial escala, long inst, Dictionary<long, string> codigos,
        IReadOnlySet<long> categoriasConPersonas, CancellationToken ct)
    {
        var lineas = await db.LineasEscalaSalarial.AsNoTracking()
            .Where(l => l.InstitucionId == inst && l.EscalaId == escala.Id && l.RetiradaEn == null).ToListAsync(ct);
        if (lineas.Count == 0)
            return Conflicto("escala_sin_lineas", "La escala no tiene categor\u00edas; revise la fecha de aplicaci\u00f3n o el cat\u00e1logo.");
        var faltan = lineas
            .Where(l => l.MontoBase is not > 0 || (l.Tipo == TipoCategoriaSalarial.Global && l.MontoGlobal is not > 0))
            .Select(l => codigos.GetValueOrDefault(l.CategoriaSalarialId, "#" + l.CategoriaSalarialId))
            .Order(StringComparer.Ordinal).ToList();
        if (faltan.Count > 0)
            return Conflicto("linea_sin_monto", "Faltan montos en las categor\u00edas: " + string.Join(", ", faltan) + ". Corr\u00edjalos antes de continuar.");

        if (escala.AplicaSalarioGlobal)
        {
            var sinGlobal = lineas
                .Where(l => l.Tipo == TipoCategoriaSalarial.BaseMasPluses && l.MontoGlobal is not > 0 && categoriasConPersonas.Contains(l.CategoriaSalarialId))
                .Select(l => codigos.GetValueOrDefault(l.CategoriaSalarialId, "#" + l.CategoriaSalarialId))
                .Order(StringComparer.Ordinal).ToList();
            if (sinGlobal.Count > 0)
                return Conflicto("categorias_sin_monto_global", "Faltan montos globales en las categor\u00edas: " + string.Join(", ", sinGlobal)
                    + ". La escala aplica al salario global y esas categor\u00edas tienen personas nombradas; indique el monto global antes de continuar.");
        }

        var ultima = await db.EscalasSalariales.AsNoTracking()
            .Where(e => e.InstitucionId == inst && e.Estado == EstadoEscala.Aprobada && e.Id != escala.Id)
            .MaxAsync(e => e.FechaAplicacion, ct);
        if (ultima is { } u && escala.FechaAplicacion is { } f && f <= u)
            return Conflicto("fecha_no_posterior", $"La fecha de aplicaci\u00f3n debe ser posterior a la de la \u00faltima escala aprobada ({u:dd/MM/yyyy}).");
        return null;
    }

    /// <summary>Categorias con al menos una persona nombrada a la fecha de aplicacion (se lee antes de abrir la transaccion de planilla).</summary>
    private static async Task<IReadOnlySet<long>> CategoriasConPersonasAsync(IFuenteInsumos insumos, long inst, EscalaSalarial escala, CancellationToken ct)
    {
        if (!escala.AplicaSalarioGlobal || escala.FechaAplicacion is not { } fecha) return new HashSet<long>();
        return (await insumos.NombramientosVigentesAsync(inst, fecha, ct))
            .Where(n => n.CategoriaSalarialId != null).Select(n => n.CategoriaSalarialId!.Value).ToHashSet();
    }

    private static IResult? Negativos(ArmadoEscala d) =>
        d.ValorProfesional < 0 || d.ValorNoProfesional < 0
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["aumentos"] = ["Los aumentos no pueden ser negativos."] })
            : null;

    private static IResult Regla(ReglaEscalaException ex) =>
        ex.Codigo == "aumento_negativo"
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["aumentos"] = [ex.Message] })
            : Conflicto(ex.Codigo, ex.Message);

    /// <summary>Respuesta para un error de la BD al guardar: la segunda barrera de las reglas de fecha, apertura y separacion de funciones.</summary>
    private static IResult PorPostgres(PostgresException pg, DbUpdateException original) => (pg.SqlState, pg.ConstraintName) switch
    {
        (PostgresErrorCodes.UniqueViolation, "ux_escala_salarial_aprobada_fecha") =>
            Conflicto("fecha_no_posterior", "Ya existe una escala aprobada para esa fecha de aplicaci\u00f3n; no se cambi\u00f3 nada."),
        (PostgresErrorCodes.UniqueViolation, _) =>
            Conflicto("escala_abierta", "Ya existe una escala abierta (en borrador o por aprobar)."),
        (PostgresErrorCodes.CheckViolation, "ck_escala_salarial_dos_personas") =>
            Results.Json(new { codigo = "misma_persona", mensaje = "Quien arm\u00f3 o envi\u00f3 la escala no puede aprobarla ni rechazarla." },
                statusCode: StatusCodes.Status403Forbidden),
        (PostgresErrorCodes.CheckViolation, _) => Inmutable(),
        // Cualquier otro error de la BD (permiso 42501, FK 23503, trigger inesperado) no es "escala inmutable": se relanza (500; el middleware lo registra con su traza).
        _ => throw original,
    };

    private static IResult Inmutable() =>
        Conflicto("escala_inmutable", "La escala ya fue enviada o resuelta y no se puede modificar; rech\u00e1cela o an\u00fclela y arme otra.");

    private static IResult Conflicto(string codigo, string mensaje) => Results.Conflict(new { codigo, mensaje });

    private static async Task<EscalaSalarial?> BloquearAsync(PlanillasDbContext db, long id, long inst, CancellationToken ct) =>
        (await db.EscalasSalariales
            .FromSql($"SELECT * FROM planilla.escala_salarial WHERE id = {id} AND institucion_id = {inst} FOR UPDATE")
            .AsTracking().ToListAsync(ct)).SingleOrDefault();

    private static async Task<Dictionary<long, string>> CodigosAsync(Gente360DbContext general, long inst, CancellationToken ct) =>
        await general.CategoriasSalariales.AsNoTracking().Where(c => c.InstitucionId == inst)
            .ToDictionaryAsync(c => c.Id, c => c.CodigoCategoria, ct);

    private static async Task<EscalaDetalle?> DetalleAsync(long id, long inst, PlanillasDbContext db, Gente360DbContext general, CancellationToken ct)
    {
        var e = await db.EscalasSalariales.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (e is null) return null;
        var lineas = await db.LineasEscalaSalarial.AsNoTracking()
            .Where(l => l.InstitucionId == inst && l.EscalaId == id && l.RetiradaEn == null).ToListAsync(ct);
        var codigos = await CodigosAsync(general, inst, ct);
        var dtos = lineas
            .Select(l => new LineaDto(l.Id, l.CategoriaSalarialId, codigos.GetValueOrDefault(l.CategoriaSalarialId, ""), l.Profesional, l.Tipo.ToString(),
                l.MontoBaseAnterior, l.MontoGlobalAnterior, l.MontoBase, l.MontoGlobal, l.AjustadaAMano))
            .OrderBy(l => l.Codigo, StringComparer.Ordinal).ToList();
        return new EscalaDetalle(e.Id, e.Numero, e.Estado.ToString(), e.FechaAplicacion, e.AplicaSalarioGlobal,
            e.TipoAumentoProfesional?.ToString(), e.ValorAumentoProfesional, e.TipoAumentoNoProfesional?.ToString(), e.ValorAumentoNoProfesional,
            e.EscalaBaseId, e.Resolucion, e.Observacion, e.MotivoRechazo, e.CreadaPor, e.CreadaEn, e.EnviadaPor, e.EnviadaEn,
            e.ResueltaPor, e.ResueltaEn, e.AnuladaPor, e.AnuladaEn, dtos);
    }

    private static decimal Redondear(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    private static string Json(EscalaSalarial e) => JsonSerializer.Serialize(new { escalaId = e.Id, numero = e.Numero });

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
}
