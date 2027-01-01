using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Gente360.Infraestructura.Planillas.AumentoEscala;

/// <summary>Por qué no se generó la acción de una persona (se informa sin montos).</summary>
public enum MotivoNoGenerada
{
    SinTipoAccion, SinPerfilPago, SinPlaza, SinCategoria, CategoriaFueraDeEscala, EsquemaNoCalza,
    AccionAnteriorPendiente, CompuestoIncalculable,
    /// <summary>La base de datos rechazo la accion o la fila de esa persona al generar (se revirtio solo ella; el resto siguio).</summary>
    ErrorAlGenerar,
}

/// <summary>Código estable y mensaje (sin montos) de cada <see cref="MotivoNoGenerada"/>.</summary>
public static class MotivosNoGenerada
{
    public static string Codigo(MotivoNoGenerada m) => m switch
    {
        MotivoNoGenerada.SinTipoAccion => "sin_tipo_accion",
        MotivoNoGenerada.SinPerfilPago => "sin_perfil_pago",
        MotivoNoGenerada.SinPlaza => "sin_plaza",
        MotivoNoGenerada.SinCategoria => "sin_categoria",
        MotivoNoGenerada.CategoriaFueraDeEscala => "categoria_fuera_de_escala",
        MotivoNoGenerada.EsquemaNoCalza => "esquema_no_calza",
        MotivoNoGenerada.AccionAnteriorPendiente => "accion_anterior_pendiente",
        MotivoNoGenerada.CompuestoIncalculable => "compuesto_incalculable",
        MotivoNoGenerada.ErrorAlGenerar => "error_al_generar",
        _ => throw new ArgumentOutOfRangeException(nameof(m)),
    };

    public static string Mensaje(MotivoNoGenerada m) => m switch
    {
        MotivoNoGenerada.SinTipoAccion => "No hay un tipo de acci\u00f3n de personal activo de la clase que le corresponde.",
        MotivoNoGenerada.SinPerfilPago => "La persona no tiene un perfil de pago aprobado vigente en la fecha de aplicaci\u00f3n.",
        MotivoNoGenerada.SinPlaza => "El nombramiento no tiene plaza.",
        MotivoNoGenerada.SinCategoria => "La plaza del nombramiento no tiene categor\u00eda salarial.",
        MotivoNoGenerada.CategoriaFueraDeEscala => "La categor\u00eda salarial de la plaza no est\u00e1 en la escala o no tiene salario reconocido de partida.",
        MotivoNoGenerada.EsquemaNoCalza => "El esquema salarial de la persona no calza con el tipo de la categor\u00eda en la escala.",
        MotivoNoGenerada.AccionAnteriorPendiente => "La persona tiene pendiente de aplicar la acci\u00f3n de una escala anterior.",
        MotivoNoGenerada.CompuestoIncalculable => "No se pudo calcular el salario compuesto de la persona (pluses o carrera profesional).",
        MotivoNoGenerada.ErrorAlGenerar =>
            "No se pudo registrar la acci\u00f3n de la persona: la base de datos rechaz\u00f3 sus datos. Revise sus datos salariales y vuelva a generar; si persiste, avise a soporte.",
        _ => throw new ArgumentOutOfRangeException(nameof(m)),
    };
}

/// <summary>
/// Evaluación de un nombramiento vigente en la fecha de aplicación: <c>Decision</c> si se puede generar, o <c>Motivo</c> si no.
/// <c>MontoAnterior</c>/<c>EsquemaAnterior</c>: salario reconocido en A−1 (null si no se llegó a leer).
/// </summary>
public sealed record EvaluacionNombramiento(long PersonaId, string Persona, long NombramientoId, long? CategoriaSalarialId,
    DecisionAumento? Decision, MotivoNoGenerada? Motivo, decimal? MontoAnterior, EsquemaSalarial? EsquemaAnterior);

/// <summary>Conteos de una generación y las evaluaciones que no se generaron (con su motivo).</summary>
public sealed record ResultadoGeneracion(int Generadas, int YaExistian, IReadOnlyList<EvaluacionNombramiento> NoGeneradas);

/// <summary>La escala no admite generar acciones: <c>escala_no_aprobada</c> (no existe o no está Aprobada) o <c>escala_inicial</c>.</summary>
public sealed class EscalaNoGenerableException(string codigo, string mensaje) : Exception(mensaje)
{
    public string Codigo { get; } = codigo;
}

/// <summary>Generador de las acciones de personal de una escala salarial aprobada (Inc 38, §7.2 y §7.3).</summary>
public interface IGeneradorAccionesEscala
{
    /// <summary>Evalúa (sin escribir) los nombramientos vigentes en A que aún no tienen fila viva para la escala.</summary>
    Task<IReadOnlyList<EvaluacionNombramiento>> EvaluarAsync(long inst, long escalaId, CancellationToken ct);

    /// <summary>Crea las que faltan. Lanza <see cref="EscalaNoGenerableException"/> (<c>escala_no_aprobada</c> | <c>escala_inicial</c>).</summary>
    Task<ResultadoGeneracion> GenerarAsync(long inst, long escalaId, long actorUsuarioId, CancellationToken ct);

    /// <summary>Nombramientos vigentes en A, con permanencia anterior a A, sin fila viva para la escala (reporte de datos faltantes).</summary>
    Task<IReadOnlyList<(long PersonaId, long NombramientoId)>> SinAccionAsync(long inst, long escalaId, CancellationToken ct);
}

/// <summary>
/// Implementación del generador. Lecturas primero (Gente 360 y planillas, una conexión a la vez, todo filtrado por institución además
/// de la RLS); después una transacción por acción sobre <see cref="Gente360DbContext"/> con <see cref="TransaccionCompartida"/>:
/// la solicitud en <c>PendienteEnviar</c> y su fila de <c>planilla.salario_reconocido</c>. Un choque con
/// <c>ux_salario_reconocido_escala_persona</c> (otra generación simultánea) se deshace y cuenta como «ya existía». Sin bitácora
/// (la pone el endpoint).
/// </summary>
public sealed class GeneradorAccionesEscala(Gente360DbContext db, PlanillasDbContext planillas, IFuenteInsumos fuente,
    ISalarioReconocido salario, ILineasEscala lineas, IEstructuraSalarial estructura, IReglasCarrera reglas, TimeProvider reloj,
    ILogger<GeneradorAccionesEscala>? logger = null)
    : IGeneradorAccionesEscala
{
    private const string IndiceEscalaPersona = "ux_salario_reconocido_escala_persona";

    private readonly CompuestoPersona _compuesto = new(planillas, estructura, reglas);

    /// <summary>Evaluación con lo necesario para escribir.</summary>
    private sealed record Evaluado(EvaluacionNombramiento Evaluacion, long? TipoAccionId);

    public async Task<IReadOnlyList<EvaluacionNombramiento>> EvaluarAsync(long inst, long escalaId, CancellationToken ct)
    {
        var escala = await EscalaGenerableAsync(inst, escalaId, ct);
        return [.. (await EvaluarInternoAsync(inst, escala, ct)).Select(e => e.Evaluacion)];
    }

    public async Task<ResultadoGeneracion> GenerarAsync(long inst, long escalaId, long actorUsuarioId, CancellationToken ct)
    {
        var escala = await EscalaGenerableAsync(inst, escalaId, ct);
        var a = escala.FechaAplicacion!.Value;
        var evaluados = await EvaluarInternoAsync(inst, escala, ct);
        var generables = evaluados.Where(e => e.Evaluacion.Decision is not null).ToList();
        var noGeneradas = evaluados.Where(e => e.Evaluacion.Motivo is not null).Select(e => e.Evaluacion).ToList();
        if (generables.Count == 0) return new ResultadoGeneracion(0, 0, noGeneradas);

        var ids = generables.Select(e => e.Evaluacion.NombramientoId).ToList();
        var nombramientos = await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && ids.Contains(n.Id))
            .ToDictionaryAsync(n => n.Id, ct);

        int generadas = 0, yaExistian = 0;
        foreach (var g in generables)
        {
            var ev = g.Evaluacion;
            var d = ev.Decision!;
            var n = nombramientos[ev.NombramientoId];
            var ahora = reloj.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            try
            {
                var solicitud = Solicitud(inst, n, g.TipoAccionId!.Value, escala, a, actorUsuarioId, ahora);
                db.SolicitudesAccionPersonal.Add(solicitud);
                await db.SaveChangesAsync(ct);

                await using (var pl = await TransaccionCompartida.PlanillasAsync(db, ct))
                {
                    pl.SalariosReconocidos.Add(new SalarioReconocido
                    {
                        InstitucionId = inst, AccionId = solicitud.Id, PersonaId = ev.PersonaId, CategoriaSalarialId = ev.CategoriaSalarialId!.Value,
                        NombramientoId = ev.NombramientoId, EscalaId = escala.Id, Resultado = d.Resultado, EsquemaAnterior = ev.EsquemaAnterior!.Value,
                        EsquemaNuevo = d.EsquemaNuevo, MontoAnterior = ev.MontoAnterior!.Value, MontoNuevo = d.MontoNuevo,
                        CompuestoAnterior = d.CompuestoAnterior, CompuestoProyectado = d.CompuestoProyectado,
                        MontoGlobalCategoria = d.MontoGlobalCategoria, RigeDesde = a, GeneradoPor = actorUsuarioId, GeneradoEn = ahora,
                    });
                    await pl.SaveChangesAsync(ct);
                }
                await tx.CommitAsync(ct);
                generadas++;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: IndiceEscalaPersona })
            {
                await tx.RollbackAsync(ct);
                yaExistian++;
            }
            catch (Exception ex) when (ex is DbUpdateException or NpgsqlException && !ct.IsCancellationRequested)
            {
                // Revision final (infra C1, punto 3): un rechazo de la base para UNA persona (CHECK 23514, FK, trigger...) no corta
                // la generacion de las demas: se revierte solo la suya, se informa como no generada y se sigue. El log lleva ids,
                // tipo, SQLSTATE y restriccion; nunca el mensaje ni el detalle de Postgres (traerian la fila con sus montos).
                var pg = ex as PostgresException ?? ex.InnerException as PostgresException;
                logger?.LogError("No se pudo generar la accion de escala de la persona {PersonaId} (nombramiento {NombramientoId}, escala {EscalaId}, " +
                    "institucion {Inst}): {Tipo} {SqlState} {Restriccion}.", ev.PersonaId, ev.NombramientoId, escala.Id, inst, ex.GetType().Name,
                    pg?.SqlState, pg?.ConstraintName);
                try { await tx.RollbackAsync(ct); }
                catch (Exception ex2) when (ex2 is not OperationCanceledException)
                {
                    logger?.LogError("No se pudo revertir la generacion fallida de la persona {PersonaId} ({Tipo}).", ev.PersonaId, ex2.GetType().Name);
                }
                noGeneradas.Add(ev with { Decision = null, Motivo = MotivoNoGenerada.ErrorAlGenerar });
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
        return new ResultadoGeneracion(generadas, yaExistian, noGeneradas);
    }

    public async Task<IReadOnlyList<(long PersonaId, long NombramientoId)>> SinAccionAsync(long inst, long escalaId, CancellationToken ct)
    {
        var escala = await planillas.EscalasSalariales.AsNoTracking()
            .FirstOrDefaultAsync(e => e.InstitucionId == inst && e.Id == escalaId, ct);
        if (escala is not { Estado: EstadoEscala.Aprobada, EscalaBaseId: not null, FechaAplicacion: { } a }) return [];

        var vigentes = await fuente.NombramientosVigentesAsync(inst, a, ct);
        if (vigentes.Count == 0) return [];
        var inicios = await IniciosAsync(inst, vigentes, ct);
        var conFila = await ConFilaAsync(inst, escala.Id, vigentes, ct);
        return [.. vigentes
            .Where(v => inicios.GetValueOrDefault(v.NombramientoId) is { } inicio && inicio < a
                && !conFila.Contains((v.PersonaId, v.CategoriaSalarialId!.Value)))
            .OrderBy(v => v.PersonaId).ThenBy(v => v.NombramientoId)
            .Select(v => (v.PersonaId, v.NombramientoId))];
    }

    private async Task<EscalaSalarial> EscalaGenerableAsync(long inst, long escalaId, CancellationToken ct)
    {
        var escala = await planillas.EscalasSalariales.AsNoTracking()
            .FirstOrDefaultAsync(e => e.InstitucionId == inst && e.Id == escalaId, ct);
        if (escala is not { Estado: EstadoEscala.Aprobada, FechaAplicacion: not null })
            throw new EscalaNoGenerableException("escala_no_aprobada", "La escala salarial no est\u00e1 aprobada.");
        if (escala.EscalaBaseId is null)
            throw new EscalaNoGenerableException("escala_inicial", "La escala salarial inicial no genera acciones de personal.");
        return escala;
    }

    private async Task<List<Evaluado>> EvaluarInternoAsync(long inst, EscalaSalarial escala, CancellationToken ct)
    {
        var a = escala.FechaAplicacion!.Value;
        var vigentes = await fuente.NombramientosVigentesAsync(inst, a, ct);
        if (vigentes.Count == 0) return [];

        // Se omite (sin motivo) quien entro a su categoria en A o despues: ya cobra E (§7.1).
        var inicios = await IniciosAsync(inst, vigentes, ct);
        var conFila = await ConFilaAsync(inst, escala.Id, vigentes, ct);
        var candidatos = vigentes
            .Where(v => !(inicios.GetValueOrDefault(v.NombramientoId) is { } inicio && inicio >= a))
            .Where(v => v.CategoriaSalarialId is not { } c || !conFila.Contains((v.PersonaId, c)))
            .ToList();
        if (candidatos.Count == 0) return [];
        var personas = candidatos.Select(v => v.PersonaId).Distinct().ToList();

        // Gente 360: tipos activos de las dos clases salariales (con varios, el de menor Id).
        var tipos = (await db.TiposAccionPersonal.AsNoTracking()
                .Where(t => t.InstitucionId == inst && t.Activo
                    && (t.Clase == ClaseMovimiento.AumentoEscala || t.Clase == ClaseMovimiento.ActualizacionInformacion))
                .Select(t => new { t.Id, t.Clase })
                .ToListAsync(ct))
            .GroupBy(t => t.Clase)
            .ToDictionary(g => g.Key, g => g.Min(t => t.Id));

        // Planillas: perfil aprobado que rige en A y filas vivas sin aplicar de otras escalas.
        var perfiles = (await planillas.PerfilesPago.AsNoTracking()
                .Where(p => p.InstitucionId == inst && personas.Contains(p.PersonaId) && p.Estado == EstadoPropuesta.Aprobado
                    && p.VigenteDesde <= a && (p.VigenteHasta == null || a < p.VigenteHasta))
                .Select(p => new { p.PersonaId, p.Id, p.VigenteDesde, p.Esquema })
                .ToListAsync(ct))
            .GroupBy(p => p.PersonaId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.VigenteDesde).ThenByDescending(p => p.Id).First().Esquema);
        var pendientes = (await planillas.SalariosReconocidos.AsNoTracking()
                .Where(r => r.InstitucionId == inst && personas.Contains(r.PersonaId) && r.EscalaId != escala.Id
                    && r.AplicadoEn == null && r.AnuladoEn == null)
                .Select(r => r.PersonaId)
                .ToListAsync(ct))
            .ToHashSet();

        var lineasPorCategoria = new Dictionary<long, LineaEscalaMontos?>();
        foreach (var c in candidatos.Where(v => v.PlazaId != null && v.CategoriaSalarialId != null).Select(v => v.CategoriaSalarialId!.Value).Distinct())
            lineasPorCategoria[c] = await lineas.DeEscalaAsync(inst, escala.Id, c, ct);

        var resultado = new List<Evaluado>(candidatos.Count);
        foreach (var v in candidatos)
        {
            EvaluacionNombramiento Motivo(MotivoNoGenerada m, decimal? anterior = null, EsquemaSalarial? esquemaAnterior = null) =>
                new(v.PersonaId, v.Nombre, v.NombramientoId, v.CategoriaSalarialId, null, m, anterior, esquemaAnterior);

            // Sin ningun tipo salarial activo, falta el tipo sea cual sea la clase que toque.
            if (tipos.Count == 0) { resultado.Add(new(Motivo(MotivoNoGenerada.SinTipoAccion), null)); continue; }
            if (v.PlazaId is null) { resultado.Add(new(Motivo(MotivoNoGenerada.SinPlaza), null)); continue; }
            if (v.CategoriaSalarialId is not { } categoria) { resultado.Add(new(Motivo(MotivoNoGenerada.SinCategoria), null)); continue; }
            if (lineasPorCategoria.GetValueOrDefault(categoria) is not { } linea)
            {
                resultado.Add(new(Motivo(MotivoNoGenerada.CategoriaFueraDeEscala), null));
                continue;
            }
            if (!perfiles.TryGetValue(v.PersonaId, out var esquema)) { resultado.Add(new(Motivo(MotivoNoGenerada.SinPerfilPago), null)); continue; }
            if (!Calza(esquema, linea)) { resultado.Add(new(Motivo(MotivoNoGenerada.EsquemaNoCalza), null)); continue; }
            if (pendientes.Contains(v.PersonaId)) { resultado.Add(new(Motivo(MotivoNoGenerada.AccionAnteriorPendiente), null)); continue; }

            var anterior = await salario.BaseAsync(inst, v.NombramientoId, a.AddDays(-1), ct);
            if (anterior is null) { resultado.Add(new(Motivo(MotivoNoGenerada.CategoriaFueraDeEscala), null)); continue; }
            // El monto anterior debe estar en el mismo esquema en que se decide (el del perfil que rige en A).
            if (anterior.Esquema != esquema)
            {
                resultado.Add(new(Motivo(MotivoNoGenerada.EsquemaNoCalza, anterior.Monto, anterior.Esquema), null));
                continue;
            }

            decimal? plusesAnterior = null, plusesProyectado = null;
            if (ReglaAumentoEscala.EvaluaTraslado(esquema, linea.AplicaSalarioGlobal, linea.MontoGlobal))
            {
                var pluses = await _compuesto.PlusesAsync(inst, v.PersonaId, v.PlazaId.Value, a, anterior.Monto, linea.MontoBase!.Value, ct);
                if (pluses is not { } p)
                {
                    resultado.Add(new(Motivo(MotivoNoGenerada.CompuestoIncalculable, anterior.Monto, anterior.Esquema), null));
                    continue;
                }
                (plusesAnterior, plusesProyectado) = (p.Anterior, p.Proyectado);
            }

            var decision = ReglaAumentoEscala.Decidir(new EntradaAumento(esquema, anterior.Monto, linea.MontoBase, linea.MontoGlobal,
                linea.AplicaSalarioGlobal, plusesAnterior, plusesProyectado));
            if (!tipos.TryGetValue(decision.Clase, out var tipoId))
            {
                resultado.Add(new(Motivo(MotivoNoGenerada.SinTipoAccion, anterior.Monto, anterior.Esquema), null));
                continue;
            }
            resultado.Add(new(new EvaluacionNombramiento(v.PersonaId, v.Nombre, v.NombramientoId, categoria, decision, null, anterior.Monto,
                anterior.Esquema), tipoId));
        }
        return resultado;
    }

    /// <summary>
    /// El esquema de la persona calza con la línea: categoría Global exige persona Global con monto global; categoría BaseMasPluses
    /// admite Compuesto (con monto base) y Global solo si la línea trae monto global.
    /// </summary>
    private static bool Calza(EsquemaSalarial esquema, LineaEscalaMontos linea) => linea.Tipo switch
    {
        TipoCategoriaSalarial.Global => esquema == EsquemaSalarial.Global && linea.MontoGlobal is not null,
        _ => esquema == EsquemaSalarial.Global ? linea.MontoGlobal is not null : linea.MontoBase is not null,
    };

    /// <summary>Inicio de la permanencia en la categoría de cada nombramiento vigente (null si no tiene plaza o categoría).</summary>
    private async Task<Dictionary<long, DateOnly?>> IniciosAsync(long inst, IReadOnlyList<NombramientoInsumo> vigentes, CancellationToken ct)
    {
        var personas = vigentes.Select(v => v.PersonaId).Distinct().ToList();
        var tramos = (await db.Nombramientos.AsNoTracking()
                .Where(n => n.InstitucionId == inst && personas.Contains(n.PersonaId))
                .GroupJoin(db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst), n => n.PlazaId, p => (long?)p.Id, (n, ps) => new { n, ps })
                .SelectMany(x => x.ps.DefaultIfEmpty(), (x, p) => new
                {
                    x.n.PersonaId,
                    Tramo = new TramoNombramiento(x.n.Id, x.n.VigenciaDesde, x.n.VigenciaHasta, p == null ? null : p.CategoriaSalarialId),
                })
                .ToListAsync(ct))
            .GroupBy(x => x.PersonaId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<TramoNombramiento>)[.. g.Select(x => x.Tramo)]);
        return vigentes.ToDictionary(v => v.NombramientoId,
            v => tramos.TryGetValue(v.PersonaId, out var t) ? PermanenciaCategoria.Inicio(t, v.NombramientoId) : null);
    }

    /// <summary>(persona, categoría) que ya tienen fila viva (no anulada) para la escala.</summary>
    private async Task<HashSet<(long, long)>> ConFilaAsync(long inst, long escalaId, IReadOnlyList<NombramientoInsumo> vigentes, CancellationToken ct)
    {
        var personas = vigentes.Select(v => v.PersonaId).Distinct().ToList();
        return (await planillas.SalariosReconocidos.AsNoTracking()
                .Where(r => r.InstitucionId == inst && r.EscalaId == escalaId && r.AnuladoEn == null && personas.Contains(r.PersonaId))
                .Select(r => new { r.PersonaId, r.CategoriaSalarialId })
                .ToListAsync(ct))
            .Select(r => (r.PersonaId, r.CategoriaSalarialId))
            .ToHashSet();
    }

    private static SolicitudAccionPersonal Solicitud(long inst, Nombramiento n, long tipoAccionId, EscalaSalarial escala, DateOnly a, long actor,
        DateTimeOffset ahora) => new()
    {
        InstitucionId = inst, PersonaId = n.PersonaId, TipoAccionPersonalId = tipoAccionId, Puesto = n.Puesto, Clase = n.Clase,
        Especialidad = n.Especialidad, UnidadId = n.UnidadId, Jornada = n.Jornada, Condicion = n.Condicion, FechaEfectiva = a,
        VigenciaHastaDestino = n.VigenciaHasta, PlazaIdDestino = n.PlazaId,
        Justificacion = $"Escala salarial n\u00famero {escala.Numero}",
        Estado = EstadoSolicitudAccion.PendienteEnviar, NivelActual = 0, SolicitadoPor = actor, FechaCreacion = ahora, EscalaNumero = escala.Numero,
    };
}
