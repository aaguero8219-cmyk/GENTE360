using System.Globalization;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

/// <summary>Renglon del plan de resolucion: lo que se firma y luego se materializa (un reconocimiento por atestado, cada uno con su rige).</summary>
public sealed record LineaPlan(string AtestadoTipo, long AtestadoId, string Nombre, decimal Puntos, long ReglaId, string Norma, DateOnly Rige, DateOnly UltimoDiaPago,
    ModalidadCurso? Modalidad, decimal HorasCurso, decimal HorasUsadas, decimal HorasSobrantes);

public sealed record PlanResolucion(long SolicitudId, long PersonaId, decimal ValorPunto, decimal Proporcion, IReadOnlyList<LineaPlan> Lineas);

/// <summary>Resultado de la compuerta del servidor: o hay plan aprobable, o hay bloqueos/pendientes (409) o un error de datos (422).</summary>
public sealed record PreparacionResolucion(PlanResolucion? Plan, IReadOnlyList<string> Bloqueos, IReadOnlyList<string> Pendientes, string? Error);

public enum ResultadoConsolidacion { Resuelta, EstadoInvalido, NoExiste, SinPlan, Conflicto }

public sealed record ResumenConsolidacion(ResultadoConsolidacion Resultado, int Reconocimientos = 0, decimal Puntos = 0m, DateOnly? Rige = null);

public interface IResolucionCarrera
{
    /// <summary>
    /// Compuerta del SERVIDOR (no confia en ninguna bandera del cliente): re-evalua el estudio con los juicios/requisito enviados (mas lo persistido) y solo
    /// devuelve plan si <c>PuedeAprobar</c> (sin Bloqueos legales ni Pendientes) y hay al menos un atestado con puntos.
    /// </summary>
    Task<PreparacionResolucion> PrepararAsync(SolicitudCarrera solicitud, IReadOnlyList<JuicioEntrada>? juicios, RequisitoManoEntrada? aMano, CancellationToken ct);

    /// <summary>Persiste los juicios de afinidad (con fundamento) de los atestados de la solicitud y el requisito a mano, para que el estudio y la compuerta los recuerden.</summary>
    Task GuardarJuiciosAsync(SolicitudCarrera solicitud, long usuarioId, IReadOnlyList<JuicioEntrada>? juicios, RequisitoManoEntrada? aMano, CancellationToken ct);

    /// <summary>Guarda (reemplazando) el plan congelado de la solicitud: lo que se firma y luego se consolida.</summary>
    Task GuardarPlanAsync(PlanResolucion plan, CancellationToken ct);

    Task<PlanResolucion?> CargarPlanAsync(long inst, long solicitudId, CancellationToken ct);

    /// <summary>
    /// Consolidacion ATOMICA (una sola transaccion): reclama el estado (de <paramref name="desde"/> a Resuelta), crea un reconocimiento por atestado con su rige,
    /// las novedades Alta y actualiza el saldo de horas. Cualquier fallo revierte TODO (incluido el reclamo de estado) y devuelve Conflicto.
    /// </summary>
    /// <param name="enTx">
    /// Gancho opcional que corre DENTRO de la misma transaccion, justo despues de reclamar el estado de la solicitud y antes de leer el plan (p. ej. el recurso acogido:
    /// reclama el recurso y escribe juicios y plan). Si devuelve false se revierte todo y el resultado es EstadoInvalido; si lanza o se cancela, tambien se revierte todo.
    /// </param>
    Task<ResumenConsolidacion> ConsolidarAsync(long inst, long solicitudId, EstadoSolicitud[] desde, long? resolutorId, long? firmaId, long? documentoId, string metodo, CancellationToken ct,
        Func<CancellationToken, Task<bool>>? enTx = null);

    /// <summary>Como <see cref="GuardarJuiciosAsync"/> pero SIN abrir transaccion propia: para usarse dentro del gancho <c>enTx</c> de <see cref="ConsolidarAsync"/>.</summary>
    Task GuardarJuiciosEnTransaccionAsync(SolicitudCarrera solicitud, long usuarioId, IReadOnlyList<JuicioEntrada>? juicios, RequisitoManoEntrada? aMano, CancellationToken ct);

    /// <summary>Como <see cref="GuardarPlanAsync"/> pero SIN abrir transaccion propia: para usarse dentro del gancho <c>enTx</c> de <see cref="ConsolidarAsync"/>.</summary>
    Task GuardarPlanEnTransaccionAsync(PlanResolucion plan, CancellationToken ct);
}

/// <summary>
/// Resolucion de solicitudes de carrera (Inc 27, T19). Aprobar materializa reconocimientos + novedades + saldo en UNA transaccion; la compuerta del servidor
/// impide aprobar con requisitos legales incumplidos o pendientes. Fechas: rige por tipo de solicitud sobre el recibo (hora de Costa Rica), ultimo dia = rige + anios de la regla - 1 dia.
/// </summary>
public sealed class ResolucionCarrera(Gente360DbContext db, IEstudioCarrera estudio, IBitacoraServicio bitacora) : IResolucionCarrera
{
    private static readonly TimeSpan OffsetCR = TimeSpan.FromHours(-6);
    private const int MaxFundamento = 2000;

    public async Task<PreparacionResolucion> PrepararAsync(SolicitudCarrera sol, IReadOnlyList<JuicioEntrada>? juicios, RequisitoManoEntrada? aMano, CancellationToken ct)
    {
        var r = await estudio.EstudiarAsync(sol, true, juicios, aMano, ct);
        if (!r.Semaforo.PuedeAprobar) return new(null, r.Semaforo.Bloqueos, r.Semaforo.Pendientes, null);
        var calculo = r.Calculo!;
        var recibo = DateOnly.FromDateTime(sol.FechaRecibo.ToOffset(OffsetCR).DateTime);
        var rige = sol.Tipo == TipoSolicitud.Ajuste ? CalculadoraFechasCarrera.RigeAjuste(recibo) : CalculadoraFechasCarrera.RigeIngreso(recibo);

        var lineas = new List<LineaPlan>();
        foreach (var l in calculo.Lineas)
        {
            // Entran los atestados que puntuaron y los cursos efectivamente calculados (aunque den 0 puntos, sus horas van al saldo).
            if (l.ReglaId is not { } reglaId || (l.Puntos <= 0m && l.Modalidad is null)) continue;
            if (l.AniosVigencia <= 0)
                return new(null, [], [], $"La regla aplicada a '{l.Nombre}' no define los a\u00f1os de vigencia; corrija la regla antes de aprobar.");
            lineas.Add(new LineaPlan(l.AtestadoTipo, l.AtestadoId, l.Nombre, l.Puntos, reglaId, l.Norma ?? "", rige,
                CalculadoraFechasCarrera.UltimoDiaPago(rige, l.AniosVigencia), l.Modalidad, l.HorasCurso, l.HorasUsadas, l.HorasSobrantes));
        }
        if (!lineas.Any(l => l.Puntos > 0m))
            return new(null, [], [], "Ning\u00fan atestado de la solicitud otorga puntos: corresponde denegarla.");
        if (calculo.ValorPunto <= 0m)
            return new(null, [], [], "No hay un valor del punto vigente para valorar el reconocimiento.");
        return new(new PlanResolucion(sol.Id, sol.PersonaId, calculo.ValorPunto, calculo.Proporcion, lineas), [], [], null);
    }

    public async Task GuardarJuiciosAsync(SolicitudCarrera sol, long usuarioId, IReadOnlyList<JuicioEntrada>? juicios, RequisitoManoEntrada? aMano, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EscribirJuiciosAsync(sol, usuarioId, juicios, aMano, ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
    }

    public Task GuardarJuiciosEnTransaccionAsync(SolicitudCarrera sol, long usuarioId, IReadOnlyList<JuicioEntrada>? juicios, RequisitoManoEntrada? aMano, CancellationToken ct) =>
        EscribirJuiciosAsync(sol, usuarioId, juicios, aMano, ct);

    private async Task EscribirJuiciosAsync(SolicitudCarrera sol, long usuarioId, IReadOnlyList<JuicioEntrada>? juicios, RequisitoManoEntrada? aMano, CancellationToken ct)
    {
        var inst = sol.InstitucionId;
        var ahora = DateTimeOffset.UtcNow;
        if (juicios is { Count: > 0 })
        {
            var propios = await db.SolicitudesCarreraAtestados.AsNoTracking().Where(a => a.InstitucionId == inst && a.SolicitudId == sol.Id)
                .Select(a => new { a.AtestadoTipo, a.AtestadoId }).ToListAsync(ct);
            var existentes = await db.JuiciosCarrera.Where(j => j.InstitucionId == inst && j.SolicitudId == sol.Id).ToListAsync(ct);
            foreach (var j in juicios)
            {
                var fundamento = j.Fundamento?.Trim();
                // Un juicio vale solo con veredicto y fundamento; los de atestados ajenos a la solicitud se ignoran.
                if (j.Afin is null || string.IsNullOrEmpty(fundamento) || !propios.Any(p => p.AtestadoTipo == j.Tipo && p.AtestadoId == j.Id)) continue;
                if (fundamento.Length > MaxFundamento) fundamento = fundamento[..MaxFundamento];
                var fila = existentes.FirstOrDefault(e => e.AtestadoTipo == j.Tipo && e.AtestadoId == j.Id);
                if (fila is null)
                    db.JuiciosCarrera.Add(new JuicioAfinidadCarrera { InstitucionId = inst, SolicitudId = sol.Id, AtestadoTipo = j.Tipo, AtestadoId = j.Id, Afin = j.Afin, Fundamento = fundamento, UsuarioId = usuarioId, Fecha = ahora });
                else { fila.Afin = j.Afin; fila.Fundamento = fundamento; fila.UsuarioId = usuarioId; fila.Fecha = ahora; }
            }
            await db.SaveChangesAsync(ct);
        }
        if (aMano is not null)
        {
            var capacitaciones = aMano.Capacitaciones is { Count: > 0 } ? string.Join('\n', aMano.Capacitaciones.Select(c => c.Trim()).Where(c => c.Length > 0)) : null;
            var grado = string.IsNullOrWhiteSpace(aMano.GradoRequerido) ? null : aMano.GradoRequerido.Trim();
            var fuente = string.IsNullOrWhiteSpace(aMano.Fuente) ? null : aMano.Fuente.Trim();
            await db.Solicitudes.Where(s => s.Id == sol.Id && s.InstitucionId == inst)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.RequisitoGrado, grado).SetProperty(s => s.RequisitoCapacitaciones, string.IsNullOrEmpty(capacitaciones) ? null : capacitaciones)
                    .SetProperty(s => s.RequisitoFuente, fuente), ct);
        }
    }

    public async Task GuardarPlanAsync(PlanResolucion plan, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EscribirPlanAsync(plan, ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
    }

    public Task GuardarPlanEnTransaccionAsync(PlanResolucion plan, CancellationToken ct) => EscribirPlanAsync(plan, ct);

    private async Task EscribirPlanAsync(PlanResolucion plan, CancellationToken ct)
    {
        var sol = await db.Solicitudes.AsNoTracking().Where(s => s.Id == plan.SolicitudId).Select(s => s.InstitucionId).FirstAsync(ct);
        await db.LineasResolucionCarrera.Where(l => l.InstitucionId == sol && l.SolicitudId == plan.SolicitudId).ExecuteDeleteAsync(ct);
        var orden = 0;
        foreach (var l in plan.Lineas)
            db.LineasResolucionCarrera.Add(new LineaResolucionCarrera
            {
                InstitucionId = sol, SolicitudId = plan.SolicitudId, AtestadoTipo = l.AtestadoTipo, AtestadoId = l.AtestadoId, Nombre = Truncar(l.Nombre, 300), Puntos = l.Puntos,
                ReglaAplicadaId = l.ReglaId, Norma = Truncar(l.Norma, 300), Rige = l.Rige, UltimoDiaPago = l.UltimoDiaPago, ValorPunto = plan.ValorPunto, Proporcion = plan.Proporcion,
                Modalidad = l.Modalidad, HorasCurso = l.HorasCurso, HorasUsadas = l.HorasUsadas, HorasSobrantes = l.HorasSobrantes, Orden = orden++,
            });
        await db.SaveChangesAsync(ct);
    }

    public async Task<PlanResolucion?> CargarPlanAsync(long inst, long solicitudId, CancellationToken ct)
    {
        var filas = await db.LineasResolucionCarrera.AsNoTracking().Where(l => l.InstitucionId == inst && l.SolicitudId == solicitudId).OrderBy(l => l.Orden).ToListAsync(ct);
        if (filas.Count == 0) return null;
        var persona = await db.Solicitudes.AsNoTracking().Where(s => s.Id == solicitudId && s.InstitucionId == inst).Select(s => (long?)s.PersonaId).FirstOrDefaultAsync(ct);
        if (persona is null) return null;
        return new PlanResolucion(solicitudId, persona.Value, filas[0].ValorPunto, filas[0].Proporcion,
            filas.Select(f => new LineaPlan(f.AtestadoTipo, f.AtestadoId, f.Nombre, f.Puntos, f.ReglaAplicadaId, f.Norma, f.Rige, f.UltimoDiaPago, f.Modalidad, f.HorasCurso, f.HorasUsadas, f.HorasSobrantes)).ToList());
    }

    public async Task<ResumenConsolidacion> ConsolidarAsync(long inst, long solicitudId, EstadoSolicitud[] desde, long? resolutorId, long? firmaId, long? documentoId, string metodo, CancellationToken ct,
        Func<CancellationToken, Task<bool>>? enTx = null)
    {
        var sol = await db.Solicitudes.AsNoTracking().FirstOrDefaultAsync(s => s.Id == solicitudId && s.InstitucionId == inst, ct);
        if (sol is null) return new(ResultadoConsolidacion.NoExiste);
        // Con gancho el plan lo escribe el propio gancho dentro de la transaccion: se lee despues. Sin gancho debe existir ya.
        var lineas = enTx is null ? await CargarLineasAsync(inst, solicitudId, ct) : [];
        if (enTx is null && lineas.Count == 0) return new(ResultadoConsolidacion.SinPlan);
        var ahora = DateTimeOffset.UtcNow;
        var resolutor = resolutorId ?? sol.ResolutorId;
        var creados = new List<(ReconocimientoCarrera Rec, LineaResolucionCarrera Linea)>();
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // 1) Reclamo atomico del estado: solo una peticion (o un unico callback) pasa a Resuelta.
            var reclamada = await db.Solicitudes.Where(s => s.Id == solicitudId && s.InstitucionId == inst && desde.Contains(s.Estado))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Estado, EstadoSolicitud.Resuelta).SetProperty(s => s.ResolutorId, resolutor).SetProperty(s => s.FirmaId, firmaId)
                    .SetProperty(s => s.DocumentoResolucionId, documentoId).SetProperty(s => s.FechaResolucion, ahora).SetProperty(s => s.MetodoResolucion, metodo), ct);
            if (reclamada != 1)
            {
                await tx.RollbackAsync(ct);
                return new(ResultadoConsolidacion.EstadoInvalido);
            }
            // Cadena (Inc 27.1): un recalculo simultaneo pudo reiniciar los pasos; con el estado ya reclamado se vuelve a comprobar. El recurso acogido (Denegada) no la usa.
            if (desde.Contains(EstadoSolicitud.EnEstudio) || desde.Contains(EstadoSolicitud.EnFirma))
            {
                var cadena = await CadenaCarrera.LeerAsync(db, inst, solicitudId, ct);
                if (!cadena.ListaParaResolver && desde.Contains(EstadoSolicitud.EnEstudio)) { await tx.RollbackAsync(ct); return new(ResultadoConsolidacion.EstadoInvalido); }
                var persona = resolutor is { } uid && cadena.Existe ? await db.Usuarios.AsNoTracking().Where(u => u.Id == uid).Select(u => u.PersonaId).FirstOrDefaultAsync(ct) : null;
                if (persona is { } pid)
                    await db.AprobacionesCarrera.Where(a => a.InstitucionId == inst && a.SolicitudId == solicitudId && a.Orden == cadena.UltimoNivel && a.AprobadorPersonaId == pid && a.Estado == EstadoPasoAprobacion.Pendiente)
                        .ExecuteUpdateAsync(u => u.SetProperty(a => a.Estado, EstadoPasoAprobacion.Aprobado).SetProperty(a => a.ResueltoPor, resolutor).SetProperty(a => a.Fecha, (DateTimeOffset?)ahora), ct);
            }
            if (enTx is not null)
            {
                // Mismo tx: si el gancho pierde (false), lanza o se cancela, el reclamo de estado se revierte con todo lo demas.
                if (!await enTx(ct)) { await tx.RollbackAsync(ct); db.ChangeTracker.Clear(); return new(ResultadoConsolidacion.EstadoInvalido); }
                lineas = await CargarLineasAsync(inst, solicitudId, ct);
                if (lineas.Count == 0) { await tx.RollbackAsync(ct); db.ChangeTracker.Clear(); return new(ResultadoConsolidacion.SinPlan); }
            }

            // 2) Un reconocimiento por atestado, cada uno con su propio rige/ultimo dia. Con 0 puntos (curso que solo sumo horas al saldo) queda Historico:
            // no paga ni genera novedad, pero consume el atestado (reconocimiento unico) para que sus horas no se cuenten dos veces.
            foreach (var l in lineas)
            {
                var paga = l.Puntos > 0m;
                var rec = new ReconocimientoCarrera
                {
                    InstitucionId = inst, SolicitudId = solicitudId, PersonaId = sol.PersonaId, AtestadoTipo = l.AtestadoTipo, AtestadoId = l.AtestadoId, Origen = OrigenReconocimiento.Local,
                    Puntos = l.Puntos, Rige = l.Rige, UltimoDiaPago = paga ? l.UltimoDiaPago : null, SinVencimiento = false, ReglaAplicadaId = l.ReglaAplicadaId,
                    ValorPuntoSnapshot = l.ValorPunto, Estado = paga ? EstadoReconocimiento.Vigente : EstadoReconocimiento.Historico, NormaSustento = null,
                };
                db.Reconocimientos.Add(rec);
                creados.Add((rec, l));
            }
            await db.SaveChangesAsync(ct); // unico (atestado local) viola -> Conflicto y rollback de todo

            // 3) Novedad Alta por reconocimiento que paga: Valor es el MONTO (puntos x valor del punto); la proporcion de jornada va aparte.
            foreach (var (rec, l) in creados.Where(c => c.Rec.Puntos > 0m))
                db.Novedades.Add(new NovedadCarrera
                {
                    InstitucionId = inst, PersonaId = sol.PersonaId, ReconocimientoId = rec.Id, Tipo = TipoNovedad.Alta, Puntos = rec.Puntos, Valor = rec.Puntos * rec.ValorPuntoSnapshot,
                    Proporcion = l.Proporcion, FechaEfectiva = rec.Rige, EstadoEntrega = EstadoEntrega.Pendiente,
                });

            // 4) Saldo de horas por modalidad (nunca se mezclan): una fila por (persona, modalidad); la BD lo garantiza (unico + no negativo).
            foreach (var grupo in lineas.Where(l => l.Modalidad is not null).GroupBy(l => l.Modalidad!.Value))
            {
                var saldo = await db.SaldosHorasCarrera.FirstOrDefaultAsync(s => s.InstitucionId == inst && s.PersonaId == sol.PersonaId && s.Modalidad == grupo.Key, ct);
                var ultimo = grupo.OrderBy(l => l.Orden).Last();
                var recibidas = grupo.Sum(l => l.HorasCurso);
                var usadas = grupo.Sum(l => l.HorasUsadas);
                var previo = saldo?.HorasDisponibles ?? 0m;
                var perdidas = Math.Max(0m, previo + recibidas - usadas - ultimo.HorasSobrantes); // p. ej. el excedente que elimina el tope total
                if (saldo is null)
                {
                    saldo = new SaldoHorasCarrera { InstitucionId = inst, PersonaId = sol.PersonaId, Modalidad = grupo.Key };
                    db.SaldosHorasCarrera.Add(saldo);
                }
                saldo.HorasRecibidas += recibidas;
                saldo.HorasUsadas += usadas;
                saldo.HorasDisponibles = ultimo.HorasSobrantes;
                saldo.HorasPerdidas += perdidas;
                saldo.CursoOrigenId = ultimo.AtestadoId;
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation or Npgsql.PostgresErrorCodes.CheckViolation or Npgsql.PostgresErrorCodes.ForeignKeyViolation })
        {
            db.ChangeTracker.Clear();
            return new(ResultadoConsolidacion.Conflicto);
        }
        db.ChangeTracker.Clear();

        var puntos = lineas.Sum(l => l.Puntos);
        var rige = lineas.Min(l => l.Rige);
        await bitacora.Registrar("carrera_solicitud_resuelta", "solicitud_carrera", solicitudId.ToString(CultureInfo.InvariantCulture),
            $"puntos={puntos.ToString("0.##", CultureInfo.InvariantCulture)}|rige={rige:yyyy-MM-dd}",
            $"estado=Resuelta;metodo={metodo};reconocimientos={lineas.Count};resolutor={resolutor}", ct);
        foreach (var (rec, l) in creados)
            await bitacora.Registrar("carrera_reconocimiento_creado", "reconocimiento_carrera", rec.Id.ToString(CultureInfo.InvariantCulture), null,
                $"solicitud={solicitudId};atestado={l.AtestadoTipo}:{l.AtestadoId};puntos={rec.Puntos.ToString("0.##", CultureInfo.InvariantCulture)};rige={rec.Rige:yyyy-MM-dd};ultimoDia={rec.UltimoDiaPago:yyyy-MM-dd}", ct);
        return new(ResultadoConsolidacion.Resuelta, creados.Count, puntos, rige);
    }

    private Task<List<LineaResolucionCarrera>> CargarLineasAsync(long inst, long solicitudId, CancellationToken ct) =>
        db.LineasResolucionCarrera.AsNoTracking().Where(l => l.InstitucionId == inst && l.SolicitudId == solicitudId).OrderBy(l => l.Orden).ToListAsync(ct);

    private static string Truncar(string s, int max) => s.Length <= max ? s : s[..max];
}
