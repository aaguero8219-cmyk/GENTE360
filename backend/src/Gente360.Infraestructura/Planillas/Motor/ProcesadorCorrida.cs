using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Planillas.Corridas;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Gente360.Infraestructura.Planillas.Motor;

/// <summary>
/// Procesa corridas de precalculo (Inc 35, spec 8.1). Toma UNA corrida Pendiente o EnProceso (reclamo corto con FOR UPDATE SKIP LOCKED),
/// fija la institucion del scope ANTES de resolver cualquier DbContext (patron NotificacionesWorker: RLS = institucion), lee parametros e
/// insumos una vez y guarda un resultado por persona, cada uno en su propia transaccion junto con el avance (Listas). Si se interrumpe, la
/// corrida queda EnProceso y la siguiente pasada salta a las personas ya guardadas (reanudacion). Al final, en una sola transaccion, la
/// Terminada anterior del periodo pasa a Sustituida y esta a Terminada. Una excepcion en una persona deja a esa persona ConError con
/// <c>error_interno</c> (sin detalle al usuario; el log lleva la excepcion) y la corrida sigue. Nada se borra.
/// </summary>
/// <remarks>
/// Concurrencia: el reclamo con SKIP LOCKED evita que dos trabajadores tomen la misma corrida a la vez en el instante del reclamo; si aun
/// asi dos procesaran la misma corrida EnProceso, el indice unico (corrida, persona) rechaza el duplicado (se toma como ya guardada) y el
/// paso a Terminada es condicional (solo desde EnProceso): a lo sumo se repite trabajo, nunca un resultado.
/// </remarks>
public sealed class ProcesadorCorrida(IServiceScopeFactory fabricaScopes, TimeProvider reloj, ILogger<ProcesadorCorrida> log,
    OpcionesReintentoCorrida? reintento = null)
{
    private readonly OpcionesReintentoCorrida _reintento = reintento ?? new OpcionesReintentoCorrida();

    /// <summary>Falla de una fase de la corrida (fuera del calculo por persona); el codigo no lleva montos.</summary>
    private sealed class FallaCorrida(string codigo, Exception interna) : Exception(codigo, interna)
    {
        public string Codigo { get; } = codigo;
    }

    public const string CodigoErrorInterno = "error_interno";
    public const string EntidadCorrida = "corrida_planilla";

    private static readonly JsonSerializerOptions OpcionesJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Mensaje de cada alerta del motor: nunca lleva montos.</summary>
    public static readonly IReadOnlyDictionary<string, string> MensajesAlerta = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["cuenta_ausente"] = "La persona no tiene una cuenta de pago aprobada y vigente.",
        ["parametro_sin_validar"] = "Se us\u00f3 un par\u00e1metro con validaci\u00f3n institucional pendiente.",
        ["parametro_cambia_en_periodo"] = "Un par\u00e1metro usado cambia dentro del periodo; se aplic\u00f3 el vigente al inicio. Revise el resultado.",
        ["rebajo_parcial"] = "Una rebaja se aplic\u00f3 solo en parte por falta de neto disponible.",
        ["rebajo_no_aplicado"] = "Una rebaja no se pudo aplicar por falta de neto disponible.",
        ["pension_parcial"] = "Una pensi\u00f3n alimentaria no cabe completa. Requiere revisi\u00f3n.",
        ["neto_bajo_minimo"] = "Las rebajas de ley dejan el neto por debajo del m\u00ednimo inembargable.",
        ["renta_retenida_en_exceso"] = "Lo retenido en la primera quincena supera la renta real del mes. Requiere revisi\u00f3n.",
        ["quincena_anterior_sin_calcular"] = "La primera quincena del mes no tiene corrida terminada; la renta se proyect\u00f3.",
        ["quincena_anterior_con_error"] = "El resultado de la persona en la primera quincena del mes qued\u00f3 con error; la renta se proyect\u00f3.",
        ["minimo_inembargable_al_recibir_ausente"] = "No hay un m\u00ednimo inembargable aprobado a la fecha de recibido de un embargo; se us\u00f3 el vigente en el periodo. Revise el resultado.",
    };

    public static string MensajeAlerta(string codigo) =>
        MensajesAlerta.TryGetValue(codigo, out var m) ? m : "Alerta del c\u00e1lculo.";

    /// <summary>
    /// Toma y procesa una corrida pendiente o en proceso de cualquier institucion. Devuelve true si termino una corrida (puede haber mas)
    /// y false si no habia nada que procesar o todo lo pendiente fallo en esta pasada (se reintenta en la siguiente).
    /// </summary>
    public async Task<bool> ProcesarSiguienteAsync(CancellationToken ct)
    {
        IReadOnlyList<long> instituciones;
        using (var scope = fabricaScopes.CreateScope())
            instituciones = await scope.ServiceProvider.GetRequiredService<IRepositorioInstituciones>().IdsActivasAsync(ct);

        foreach (var inst in instituciones)
        {
            ct.ThrowIfCancellationRequested();
            if (await ProcesarSiguienteAsync(inst, ct)) return true;
        }
        return false;
    }

    /// <summary>Igual que <see cref="ProcesarSiguienteAsync(CancellationToken)"/>, solo para una institucion.</summary>
    public async Task<bool> ProcesarSiguienteAsync(long inst, CancellationToken ct)
    {
        List<long> candidatas;
        using (var scope = CrearScope(inst))
        {
            var db = scope.ServiceProvider.GetRequiredService<PlanillasDbContext>();
            var ahora = reloj.GetUtcNow();
            // Una corrida que fallo espera su turno de reintento (10 s, 60 s, 300 s...).
            candidatas = await db.Corridas.AsNoTracking()
                .Where(c => c.InstitucionId == inst && (c.Estado == EstadoCorrida.Pendiente || c.Estado == EstadoCorrida.EnProceso)
                    && (c.ProximoIntentoEn == null || c.ProximoIntentoEn <= ahora))
                .OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        }

        foreach (var id in candidatas)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!await ReclamarAsync(inst, id, ct)) continue;
                await ProcesarAsync(inst, id, ct);
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Se cuenta la falla: espera creciente y, al llegar al maximo de intentos, Fallida (libera el periodo).
                log.LogError(ex, "Fallo el procesamiento de la corrida {Corrida} de la institucion {Inst}.", id, inst);
                try { await RegistrarFallaAsync(inst, id, (ex as FallaCorrida)?.Codigo ?? "fallo_reclamo", ct); }
                catch (Exception ex2) when (ex2 is not OperationCanceledException)
                {
                    log.LogError(ex2, "No se pudo registrar la falla de la corrida {Corrida} de la institucion {Inst}.", id, inst);
                }
            }
        }
        return false;
    }

    private IServiceScope CrearScope(long inst)
    {
        var scope = fabricaScopes.CreateScope();
        // ANTES de resolver cualquier DbContext: la primera apertura de conexion fija app.institucion_id (RLS).
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
        return scope;
    }

    /// <summary>Reclamo corto: bloquea la fila sin esperar (SKIP LOCKED) y la deja EnProceso.</summary>
    private async Task<bool> ReclamarAsync(long inst, long id, CancellationToken ct)
    {
        using var scope = CrearScope(inst);
        var db = scope.ServiceProvider.GetRequiredService<PlanillasDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var tomada = await db.Database.SqlQuery<long>(
                $"SELECT id AS \"Value\" FROM planilla.corrida WHERE id = {id} AND institucion_id = {inst} AND estado IN ('Pendiente', 'EnProceso') FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);
        if (tomada.Count == 0) return false;
        var ahora = reloj.GetUtcNow();
        await db.Corridas.Where(c => c.Id == id && c.InstitucionId == inst)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Estado, EstadoCorrida.EnProceso)
                .SetProperty(c => c.IniciadaEn, c => c.IniciadaEn ?? ahora), ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// Suma un intento fallido. Antes del maximo, la corrida sigue EnProceso y no se reintenta hasta que pase la espera del intento; al
    /// llegar al maximo queda Fallida (terminal, fuera del indice de corridas en curso: el periodo admite una nueva) con su codigo y
    /// bitacora <c>corrida_fallida</c> (sin montos).
    /// </summary>
    private async Task RegistrarFallaAsync(long inst, long id, string codigo, CancellationToken ct)
    {
        using var scope = CrearScope(inst);
        var db = scope.ServiceProvider.GetRequiredService<PlanillasDbContext>();
        var c = await db.Corridas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.InstitucionId == inst, ct);
        if (c is null || c.Estado is not (EstadoCorrida.Pendiente or EstadoCorrida.EnProceso)) return;
        var intentos = c.Intentos + 1;
        var ahora = reloj.GetUtcNow();
        var fallida = intentos >= Math.Max(1, _reintento.MaxIntentos);
        var esperas = _reintento.Esperas;
        var espera = esperas.Count == 0 ? TimeSpan.Zero : esperas[Math.Min(intentos - 1, esperas.Count - 1)];
        DateTimeOffset? proximo = fallida ? null : ahora + espera;
        DateTimeOffset? fin = fallida ? ahora : null;
        var estado = fallida ? EstadoCorrida.Fallida : c.Estado;
        // Condicional sobre el intento leido: si otro trabajador ya conto esta falla, no se cuenta dos veces.
        var n = await db.Corridas.Where(x => x.Id == id && x.InstitucionId == inst && x.Intentos == c.Intentos
                && (x.Estado == EstadoCorrida.Pendiente || x.Estado == EstadoCorrida.EnProceso))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Intentos, intentos)
                .SetProperty(x => x.CodigoError, codigo)
                .SetProperty(x => x.ProximoIntentoEn, proximo)
                .SetProperty(x => x.Estado, estado)
                .SetProperty(x => x.TerminadaEn, x => fin ?? x.TerminadaEn), ct);
        if (n == 0 || !fallida) return;
        var bitacora = scope.ServiceProvider.GetService<IBitacoraServicio>();
        if (bitacora is not null)
            await bitacora.Registrar("corrida_fallida", EntidadCorrida, id.ToString(CultureInfo.InvariantCulture),
                JsonSerializer.Serialize(new { corridaId = id, periodoId = c.PeriodoId, codigo, intentos }), ct);
    }

    private async Task ProcesarAsync(long inst, long id, CancellationToken ct)
    {
        var fase = "fallo_parametros";
        try { await ProcesarFasesAsync(inst, id, f => fase = f, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException and not FallaCorrida) { throw new FallaCorrida(fase, ex); }
    }

    private async Task ProcesarFasesAsync(long inst, long id, Action<string> fase, CancellationToken ct)
    {
        using var scope = CrearScope(inst);
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<PlanillasDbContext>();

        var corrida = await db.Corridas.AsNoTracking().FirstAsync(c => c.Id == id && c.InstitucionId == inst, ct);
        var periodo = await db.Periodos.AsNoTracking().FirstAsync(p => p.Id == corrida.PeriodoId && p.InstitucionId == inst, ct);
        var parametros = await sp.GetRequiredService<LectorParametrosPeriodo>().LeerAsync(inst, periodo, ct);
        fase("fallo_armado");
        var insumos = await sp.GetRequiredService<ArmadorInsumosPersona>().ArmarAsync(inst, periodo, ct);
        var calculo = PeriodoCalculo.De(periodo);

        // Reanudacion: las personas ya guardadas en esta corrida no se recalculan.
        fase("fallo_guardado");
        var hechas = (await db.ResultadosPersona.AsNoTracking().Where(r => r.InstitucionId == inst && r.CorridaId == id)
            .Select(r => r.PersonaId).ToListAsync(ct)).ToHashSet();
        var total = hechas.Union(insumos.Select(x => x.PersonaId)).Count();
        await db.Corridas.Where(c => c.Id == id && c.InstitucionId == inst)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Total, total).SetProperty(c => c.Listas, hechas.Count), ct);

        foreach (var (personaId, ins) in insumos)
        {
            if (hechas.Contains(personaId)) continue;
            ct.ThrowIfCancellationRequested();
            await GuardarPersonaAsync(db, inst, id, personaId, ins, parametros, calculo, ct);
        }

        // Cierre: la Terminada anterior del periodo pasa a Sustituida y esta a Terminada, en la misma transaccion (en ese orden: el
        // indice unico de terminadas se revisa por sentencia).
        fase("fallo_cierre");
        int conError;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var listas = await db.ResultadosPersona.CountAsync(r => r.InstitucionId == inst && r.CorridaId == id, ct);
            conError = await db.ResultadosPersona.CountAsync(r => r.InstitucionId == inst && r.CorridaId == id && r.ConError, ct);
            var ahora = reloj.GetUtcNow();
            await db.Corridas.Where(c => c.InstitucionId == inst && c.PeriodoId == corrida.PeriodoId && c.Id != id && c.Estado == EstadoCorrida.Terminada)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Estado, EstadoCorrida.Sustituida), ct);
            var n = await db.Corridas.Where(c => c.Id == id && c.InstitucionId == inst && c.Estado == EstadoCorrida.EnProceso)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.Estado, EstadoCorrida.Terminada)
                    .SetProperty(c => c.Total, c => c.Total > listas ? c.Total : listas)
                    .SetProperty(c => c.Listas, listas)
                    .SetProperty(c => c.TerminadaEn, ahora), ct);
            if (n == 0)
            {
                // Otro trabajador ya la cerro: nada que hacer.
                await tx.RollbackAsync(ct);
                return;
            }
            await tx.CommitAsync(ct);
        }

        // La corrida ya termino: una falla de la bitacora no la reabre ni cuenta como falla de la corrida.
        try
        {
            var bitacora = sp.GetService<IBitacoraServicio>();
            if (bitacora is not null)
                await bitacora.Registrar("corrida_terminada", EntidadCorrida, id.ToString(CultureInfo.InvariantCulture),
                    JsonSerializer.Serialize(new { corridaId = id, periodoId = corrida.PeriodoId, personas = total, conError }), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No se pudo registrar en bitacora el fin de la corrida {Corrida}.", id);
        }
    }

    private async Task GuardarPersonaAsync(PlanillasDbContext db, long inst, long corridaId, long personaId, InsumosPersona ins,
        ParametrosPeriodo parametros, PeriodoCalculo calculo, CancellationToken ct)
    {
        var json = "{}";
        try
        {
            json = JsonSerializer.Serialize(ins, OpcionesJson);
            var r = MotorPlanilla.Calcular(ins, parametros, calculo);
            await GuardarAsync(db, inst, corridaId, personaId, ins, json, r, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            if (EsDuplicado(ex)) return; // otro trabajador ya guardo a esta persona en esta corrida
            log.LogError(ex, "Fallo el calculo de la persona {Persona} en la corrida {Corrida} de la institucion {Inst}.", personaId, corridaId, inst);
            var error = new ResultadoCalculo(true, CodigoErrorInterno, [], [], 0m, 0m, 0m, 0m, 0m, 0m, false);
            try { await GuardarAsync(db, inst, corridaId, personaId, ins, json, error, ct); }
            catch (Exception ex2) when (EsDuplicado(ex2)) { db.ChangeTracker.Clear(); }
        }
    }

    private static bool EsDuplicado(Exception ex) =>
        ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg }
        && pg.ConstraintName == "ux_resultado_persona_corrida_persona";

    /// <summary>Un resultado por transaccion: persona, lineas, alertas y el avance de la corrida.</summary>
    private static async Task GuardarAsync(PlanillasDbContext db, long inst, long corridaId, long personaId, InsumosPersona ins, string json,
        ResultadoCalculo r, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rp = new ResultadoPersona
        {
            InstitucionId = inst, CorridaId = corridaId, PersonaId = personaId,
            NombramientoIds = string.Join(',', ins.Nombramientos.Select(n => n.NombramientoId).Distinct().Order()),
            InsumosJson = json, Huella = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json))),
            Bruto = r.Bruto, CargasPersona = r.CargasPersona, Renta = r.Renta, OtrasRebajas = r.OtrasRebajas, Neto = r.Neto,
            CargasPatronales = r.CargasPatronales, ConError = r.ConError, CodigoError = r.ConError ? r.CodigoError ?? CodigoErrorInterno : null,
            RequiereRevision = r.RequiereRevision,
        };
        db.ResultadosPersona.Add(rp);
        await db.SaveChangesAsync(ct);

        var orden = 0;
        foreach (var l in r.Lineas)
            db.ResultadosLinea.Add(new ResultadoLinea
            {
                InstitucionId = inst, ResultadoId = rp.Id, Orden = ++orden, Clase = l.Clase, Origen = Cortar(l.Origen, 100),
                Descripcion = Cortar(l.Descripcion, 300), Base = l.Base, Cantidad = l.Cantidad, Tasa = l.Tasa, Monto = l.Monto,
                MontoSolicitado = l.MontoSolicitado, Explicacion = l.Explicacion, Cotiza = l.Cotiza, GravaRenta = l.GravaRenta,
                SumaAguinaldo = l.SumaAguinaldo, SumaSalarioEscolar = l.SumaSalarioEscolar,
            });
        foreach (var a in r.Alertas.Distinct())
            db.ResultadosAlerta.Add(new ResultadoAlerta { InstitucionId = inst, ResultadoId = rp.Id, Codigo = Cortar(a, 60), Mensaje = MensajeAlerta(a) });
        await db.SaveChangesAsync(ct);

        await db.Corridas.Where(c => c.Id == corridaId && c.InstitucionId == inst)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Listas, c => c.Listas + 1), ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
    }

    private static string Cortar(string s, int max) => s.Length <= max ? s : s[..max];
}

/// <summary>Reintentos de una corrida que falla fuera del calculo por persona (inyectable para pruebas).</summary>
public sealed class OpcionesReintentoCorrida
{
    /// <summary>Al llegar a este numero de fallas la corrida queda Fallida.</summary>
    public int MaxIntentos { get; init; } = 3;

    /// <summary>Espera antes del reintento tras la falla 1, 2, 3...; la ultima se repite.</summary>
    public IReadOnlyList<TimeSpan> Esperas { get; init; } = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(300)];
}
