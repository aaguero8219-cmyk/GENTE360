using System.Globalization;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Firma;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.ManualPuestos;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.AumentoEscala;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Gente360.Infraestructura.AccionesPersonal;

/// <summary>Crear (con snapshot de la cadena), consultas y cancelar (T3); Bandeja, Aprobar y Rechazar (transaccionales) llegan en T4.</summary>
public sealed class SolicitudAccionPersonalRepositorio(Gente360DbContext db, Carrera.IRevisionPorMovimiento? revisionCarrera = null,
    IAplicacionSalarioReconocido? salarial = null, ILogger<SolicitudAccionPersonalRepositorio>? logger = null) : ISolicitudAccionPersonalRepositorio
{
    /// <summary>
    /// Carga la accion con su fila BLOQUEADA (<c>FOR UPDATE</c>) dentro de la transaccion abierta y devuelve su estado ACTUAL (descarta
    /// una copia rastreada vieja). Todo camino que resuelve la accion (aprobar, rechazar, aplicar, cerrar la firma, cancelar) la
    /// bloquea PRIMERO: asi dos resoluciones concurrentes se serializan y la segunda re-valida el estado (sin actualizaciones
    /// perdidas).
    /// ORDEN GLOBAL DE CANDADOS (sin ciclos): accion propia (esta fila) -> persona (advisory de planilla) -> salario reconocido
    /// -> componentes/perfil. Quien ya tiene la persona NUNCA espera la fila de otra accion: el ascenso que cancela las acciones
    /// de escala de la persona las toma con FOR UPDATE SKIP LOCKED (AplicacionSalarioReconocido.CancelarPorCambioCategoriaAsync).
    /// </summary>
    private async Task<SolicitudAccionPersonal?> CargarBloqueadaAsync(long inst, long id, CancellationToken ct)
    {
        foreach (var e in db.ChangeTracker.Entries<SolicitudAccionPersonal>().Where(e => e.Entity.Id == id).ToList())
            e.State = EntityState.Detached;
        return (await db.SolicitudesAccionPersonal
            .FromSqlInterpolated($"SELECT * FROM solicitud_accion_personal WHERE institucion_id = {inst} AND id = {id} FOR UPDATE")
            .ToListAsync(ct)).FirstOrDefault();
    }

    /// <summary>Clase de movimiento del TIPO de la accion (null si el tipo no existe).</summary>
    private Task<ClaseMovimiento?> ClaseAsync(long inst, long tipoId, CancellationToken ct) =>
        db.TiposAccionPersonal.AsNoTracking().Where(t => t.InstitucionId == inst && t.Id == tipoId)
            .Select(t => (ClaseMovimiento?)t.Clase).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Anula el salario reconocido vivo de la accion (Inc 38) dentro de la transaccion abierta. Solo para las clases salariales: las
    /// demas acciones no tocan el esquema planilla (revision final, infra I3). Una salarial sin el servicio falla cerrado (lanza y
    /// el llamador revierte), en vez de dejar la accion resuelta con su fila viva.
    /// </summary>
    private async Task AnularSalarioAsync(long inst, SolicitudAccionPersonal sol, CancellationToken ct)
    {
        if ((await ClaseAsync(inst, sol.TipoAccionPersonalId, ct))?.EsSalarial() != true) return;
        if (salarial is null)
            throw new InvalidOperationException("La acci\u00f3n es salarial y no est\u00e1 disponible el servicio del salario reconocido.");
        await salarial.AnularAsync(db, inst, sol.Id, ct);
    }

    /// <summary>
    /// Clases salariales (revision final, C-1): el paso a marcar es SOLO el de la persona aprobadora en el nivel actual, sin el
    /// fallback de administracion, y con la fila bloqueada se revalida la separacion de deberes (ni quien envio ni la destinataria).
    /// </summary>
    private static AprobacionAccion? PasoSalarial(IReadOnlyList<AprobacionAccion> cadena, SolicitudAccionPersonal sol, long? personaAprobadoraId,
        long usuarioId)
    {
        if (personaAprobadoraId is not { } pid || pid == sol.PersonaId || sol.SolicitadoPor == usuarioId) return null;
        return cadena.FirstOrDefault(c => c.Orden == sol.NivelActual && c.Estado == EstadoPasoAprobacion.Pendiente && c.AprobadorPersonaId == pid);
    }

    /// <summary>EntidadTipo con que la SolicitudFirma (Inc 14) liga a una accion de personal (ver RubricaCallbackEndpoints).</summary>
    public const string EntidadFirma = "accion_personal";

    // AplicarAsync deja aqui el movimiento SOLO hasta que el llamador lo toma (TomarMovimiento, mismo flujo sincrono); la revision de carrera
    // se dispara con ese valor local DESPUES del commit (T20), fail-safe. Asi nada queda en la instancia scoped si el commit falla.
    private Carrera.MovimientoPersonal? _movimientoAplicado;

    private Carrera.MovimientoPersonal? TomarMovimiento()
    {
        var m = _movimientoAplicado;
        _movimientoAplicado = null;
        return m;
    }

    private async Task RevisarCarreraAsync(Carrera.MovimientoPersonal? movimiento, CancellationToken ct)
    {
        if (movimiento is null || revisionCarrera is null) return;
        // Despues del commit: la accion YA quedo aplicada. Una falla aqui se registra y no cambia el resultado (revision T9, ronda 2).
        try { await revisionCarrera.ProcesarSeguroAsync(movimiento, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(ex, "Fallo la revision de carrera posterior a aplicar una accion de personal (persona {PersonaId}).", movimiento.PersonaId);
        }
    }


    public async Task<long> CrearAsync(SolicitudAccionPersonal solicitud, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inst = solicitud.InstitucionId;

        // SNAPSHOT: copia (orden, aprobador) de la cadena vigente del tipo; despues la solicitud ya no depende de la configuracion.
        var pasos = await (
            from t in db.TiposAccionPersonal.AsNoTracking()
            join p in db.PasosAprobacionTipo.AsNoTracking() on new { Id = t.TipoAprobacionId, t.InstitucionId } equals new { Id = p.TipoAprobacionId, p.InstitucionId }
            where t.InstitucionId == inst && t.Id == solicitud.TipoAccionPersonalId
            orderby p.Orden, p.AprobadorPersonaId
            select new { p.Orden, p.AprobadorPersonaId }).ToListAsync(ct);
        if (pasos.Count == 0) throw new InvalidOperationException("El tipo de aprobaci\u00f3n no tiene pasos.");

        db.SolicitudesAccionPersonal.Add(solicitud);
        await db.SaveChangesAsync(ct);
        db.AprobacionesAccion.AddRange(pasos.Select(p => new AprobacionAccion
        {
            InstitucionId = inst, SolicitudId = solicitud.Id, Orden = p.Orden, AprobadorPersonaId = p.AprobadorPersonaId,
            Estado = EstadoPasoAprobacion.Pendiente,
        }));
        Registrar(inst, solicitud.Id, "accion_personal_propuesta", usuarioId, new
        {
            personaId = solicitud.PersonaId, tipoAccionPersonalId = solicitud.TipoAccionPersonalId,
            fechaEfectiva = solicitud.FechaEfectiva.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            pasos = pasos.Select(p => new { orden = p.Orden, aprobadorPersonaId = p.AprobadorPersonaId }),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return solicitud.Id;
    }

    public async Task<SolicitudAccionDetalle?> ObtenerAsync(long inst, long id, CancellationToken ct = default)
    {
        var s = await db.SolicitudesAccionPersonal.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == id, ct);
        if (s is null) return null;
        var cadena = await db.AprobacionesAccion.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitudId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        return new SolicitudAccionDetalle(s, cadena);
    }

    public async Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorProponenteAsync(long inst, long solicitadoPor, CancellationToken ct = default) =>
        await db.SolicitudesAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.SolicitadoPor == solicitadoPor)
            .OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<SolicitudAccionPersonal>> ListarPorInstitucionAsync(long inst, EstadoSolicitudAccion? estado, CancellationToken ct = default) =>
        await db.SolicitudesAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == inst && (estado == null || x.Estado == estado))
            .OrderByDescending(x => x.FechaCreacion).ThenByDescending(x => x.Id).ToListAsync(ct);

    public async Task<(IReadOnlyList<ItemBandejaAccion> Items, int Total)> BandejaAsync(
        long inst, long? personaAprobadoraId, bool todas, int pagina, int tamano, CancellationToken ct = default)
    {
        if (!todas && personaAprobadoraId is null) return ([], 0);
        var consulta =
            from s in db.SolicitudesAccionPersonal.AsNoTracking()
            join p in db.Personas.AsNoTracking() on s.PersonaId equals p.Id
            join t in db.TiposAccionPersonal.AsNoTracking() on s.TipoAccionPersonalId equals t.Id
            where s.InstitucionId == inst && p.InstitucionId == inst && t.InstitucionId == inst
                  && s.Estado == EstadoSolicitudAccion.EnAprobacion
                  // el admin ve todas; el aprobador solo si le toca el NIVEL ACTUAL (una fila Pendiente en Orden==NivelActual)
                  && (todas || db.AprobacionesAccion.Any(a => a.InstitucionId == inst && a.SolicitudId == s.Id
                        && a.Orden == s.NivelActual && a.AprobadorPersonaId == personaAprobadoraId!.Value
                        && a.Estado == EstadoPasoAprobacion.Pendiente))
            orderby s.FechaCreacion, s.Id
            select new
            {
                s.Id, s.PersonaId, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.UnidadId,
                s.TipoAccionPersonalId, TipoNombre = t.Nombre, s.NivelActual, s.FechaEfectiva, s.FechaCreacion, t.Clase,
            };
        var total = await consulta.CountAsync(ct);
        var filas = await consulta.Skip((Math.Max(pagina, 1) - 1) * tamano).Take(tamano).ToListAsync(ct);
        var items = filas.Select(f => new ItemBandejaAccion(f.Id, f.PersonaId,
            string.Join(' ', new[] { f.Nombre, f.PrimerApellido, f.SegundoApellido }.Where(x => !string.IsNullOrWhiteSpace(x))),
            f.UnidadId, f.TipoAccionPersonalId, f.TipoNombre, f.NivelActual, f.FechaEfectiva, f.FechaCreacion, f.Clase)).ToList();
        return (items, total);
    }

    /// <summary>
    /// Aprueba el NIVEL ACTUAL (cualquier aprobador del nivel lo satisface, R2): si no es el ultimo nivel avanza
    /// NivelActual al siguiente orden; si lo es, auto-aplica el nombramiento en la MISMA transaccion. La autorizacion
    /// del actor (nivel actual + separacion de deberes) la resuelve el endpoint; aqui se re-verifica el estado.
    /// </summary>
    public async Task<ResultadoResolucionAccion> AprobarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await CargarBloqueadaAsync(inst, id, ct);
        if (sol is null) return ResultadoResolucionAccion.NoEncontrada;
        if (sol.Estado != EstadoSolicitudAccion.EnAprobacion) return ResultadoResolucionAccion.EstadoInvalido;

        var cadena = await db.AprobacionesAccion.Where(x => x.InstitucionId == inst && x.SolicitudId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        var esSalarial = (await ClaseAsync(inst, sol.TipoAccionPersonalId, ct))?.EsSalarial() == true;
        var paso = esSalarial ? PasoSalarial(cadena, sol, personaAprobadoraId, usuarioId) : PasoAMarcar(cadena, sol.NivelActual, personaAprobadoraId);
        if (paso is null) return ResultadoResolucionAccion.NoEsAprobador;

        var ahora = DateTimeOffset.UtcNow;
        var ultimoOrden = cadena.Max(c => c.Orden);
        if (sol.NivelActual < ultimoOrden)
        {
            paso.Estado = EstadoPasoAprobacion.Aprobado;
            paso.ResueltoPor = usuarioId;
            paso.Fecha = ahora;
            sol.NivelActual = cadena.Where(c => c.Orden > sol.NivelActual).Min(c => c.Orden); // siguiente orden presente
            Registrar(inst, id, "accion_personal_nivel_aprobado", usuarioId, new { nivel = paso.Orden, nivelActual = sol.NivelActual });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return ResultadoResolucionAccion.Resuelta;
        }

        // Inc 38, clases salariales: la aprobacion queda firme aunque la aplicacion choque (§7.4). Se marca el paso, la accion
        // pasa a FirmadaPendienteAplicar y se confirma; despues se intenta aplicar en su propia transaccion. Si choca, queda
        // FirmadaPendienteAplicar con el motivo y se reintenta con Aplicar. El detalle dice si se aplico.
        if (esSalarial)
        {
            paso.Estado = EstadoPasoAprobacion.Aprobado;
            paso.ResueltoPor = usuarioId;
            paso.Fecha = ahora;
            sol.Estado = EstadoSolicitudAccion.FirmadaPendienteAplicar;
            Registrar(inst, id, "accion_personal_nivel_aprobado", usuarioId, new { nivel = paso.Orden, nivelActual = sol.NivelActual });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            await tx.DisposeAsync();

            var r = await IntentarAplicarAsync(inst, id, usuarioId, documentoFirmadoId: null, EstadoSolicitudAccion.FirmadaPendienteAplicar, ct);
            if (r is not (ResultadoResolucionAccion.Resuelta or ResultadoResolucionAccion.NoEncontrada or ResultadoResolucionAccion.EstadoInvalido))
                await MarcarPendienteAplicarAsync(inst, id, documentoFirmadoId: null, r, usuarioId, EstadoSolicitudAccion.FirmadaPendienteAplicar, ct);
            return ResultadoResolucionAccion.Resuelta;
        }

        // ultimo nivel: auto-aplicar. Si falla (sin vigente / rango vacio / carrera / solape) la tx se revierte al disponer.
        var aplicacion = await AplicarAsync(inst, sol, usuarioId, ct);
        var movimiento = TomarMovimiento();
        if (aplicacion != ResultadoResolucionAccion.Resuelta) return aplicacion;

        paso.Estado = EstadoPasoAprobacion.Aprobado;
        paso.ResueltoPor = usuarioId;
        paso.Fecha = ahora;
        sol.Estado = EstadoSolicitudAccion.Aprobada;
        sol.ResueltoPor = usuarioId;
        sol.FechaResolucion = ahora;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await RevisarCarreraAsync(movimiento, ct);
        return ResultadoResolucionAccion.Resuelta;
    }

    public async Task<ResultadoResolucionAccion> RechazarAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await CargarBloqueadaAsync(inst, id, ct);
        if (sol is null) return ResultadoResolucionAccion.NoEncontrada;
        if (sol.Estado != EstadoSolicitudAccion.EnAprobacion) return ResultadoResolucionAccion.EstadoInvalido;

        var cadena = await db.AprobacionesAccion.Where(x => x.InstitucionId == inst && x.SolicitudId == id)
            .OrderBy(x => x.Orden).ThenBy(x => x.AprobadorPersonaId).ToListAsync(ct);
        var paso = (await ClaseAsync(inst, sol.TipoAccionPersonalId, ct))?.EsSalarial() == true
            ? PasoSalarial(cadena, sol, personaAprobadoraId, usuarioId)
            : PasoAMarcar(cadena, sol.NivelActual, personaAprobadoraId);
        if (paso is null) return ResultadoResolucionAccion.NoEsAprobador;

        var ahora = DateTimeOffset.UtcNow;
        paso.Estado = EstadoPasoAprobacion.Rechazado;
        paso.ResueltoPor = usuarioId;
        paso.Fecha = ahora;
        paso.Motivo = motivo;
        sol.Estado = EstadoSolicitudAccion.Rechazada;
        sol.MotivoRechazo = motivo;
        sol.ResueltoPor = usuarioId;
        sol.FechaResolucion = ahora;
        Registrar(inst, id, "accion_personal_rechazada", usuarioId, new { estado = "Rechazada", nivel = paso.Orden, motivo });
        await AnularSalarioAsync(inst, sol, ct); // Inc 38: rechazar anula la fila; la escala puede volver a generarla
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionAccion.Resuelta;
    }

    /// <summary>El paso del nivel a marcar: el de la propia persona aprobadora, o (bypass admin) cualquiera pendiente del nivel.</summary>
    private static AprobacionAccion? PasoAMarcar(IReadOnlyList<AprobacionAccion> cadena, int nivelActual, long? personaAprobadoraId)
    {
        var pendientes = cadena.Where(c => c.Orden == nivelActual && c.Estado == EstadoPasoAprobacion.Pendiente).ToList();
        if (pendientes.Count == 0) return null;
        return pendientes.FirstOrDefault(c => personaAprobadoraId is { } pid && c.AprobadorPersonaId == pid) ?? pendientes[0];
    }

    /// <summary>
    /// Aplicacion del nombramiento (espeja CesarAsync): cierra CONDICIONALMENTE el vigente a FechaEfectiva y da de alta
    /// el destino, dejando enlazado NombramientoResultanteId y una bitacora. Devuelve la causa (sin aplicar) si no hay vigente,
    /// el rango quedaria vacio, se perdio la carrera o el nuevo solapa (restriccion de exclusion); el llamador revierte.
    /// NUNCA cambia Persona.Estado (esto no es un cese).
    /// </summary>
    private async Task<ResultadoResolucionAccion> AplicarAsync(long inst, SolicitudAccionPersonal sol, long? usuarioId, CancellationToken ct)
    {
        // Inc 38: las clases salariales no crean nombramiento (ni NombramientoResultanteId ni revision de carrera): aplican su
        // salario reconocido en los dos esquemas sobre esta misma transaccion.
        if ((await ClaseAsync(inst, sol.TipoAccionPersonalId, ct))?.EsSalarial() == true)
            return salarial is null
                ? ResultadoResolucionAccion.SalarioReconocidoNoEncontradoAlAplicar
                : await salarial.AplicarAsync(db, inst, sol, usuarioId, ct);

        var vigente = await db.Nombramientos.AsNoTracking().FirstOrDefaultAsync(n => n.InstitucionId == inst
            && n.PersonaId == sol.PersonaId && n.VigenciaDesde <= sol.FechaEfectiva
            && (n.VigenciaHasta == null || n.VigenciaHasta > sol.FechaEfectiva), ct);
        if (vigente is null) return ResultadoResolucionAccion.SinVigenteAlAplicar;                           // no hay nombramiento vigente a la fecha efectiva
        if (sol.FechaEfectiva <= vigente.VigenciaDesde) return ResultadoResolucionAccion.RangoVacioAlAplicar; // el rango del cerrado quedaria vacio

        // El destino OCUPA una plaza (espeja el alta de T4). Se valida ANTES de cerrar el vigente: si es invalida,
        // se retorna sin tocar nada y el llamador revierte la tx (el vigente sigue abierto). Calce = Unidad + Clase +
        // Jornada (NO la condicion); la plaza debe existir en la misma institucion y estar Activa.
        if (sol.PlazaIdDestino is not { } plazaId) return ResultadoResolucionAccion.PlazaInvalidaAlAplicar;
        var plaza = await db.Plazas.AsNoTracking().FirstOrDefaultAsync(p => p.Id == plazaId && p.InstitucionId == inst, ct);
        if (plaza is null || plaza.Estado != EstadoPlaza.Activa
            || plaza.UnidadId != sol.UnidadId || plaza.Clase != sol.Clase || plaza.Jornada != sol.Jornada)
            return ResultadoResolucionAccion.PlazaInvalidaAlAplicar;

        // Inc 30, orden de bloqueo: TODAS las plazas que esta aplicacion toca (destino y la del vigente) se bloquean FOR UPDATE,
        // en orden de id, ANTES de escribir cualquier nombramiento. Asi ninguna transaccion espera un bloqueo de plaza
        // teniendo ya filas de nombramiento escritas, y no hay ciclo con CrearAsync (plaza primero) ni con otra aplicacion.
        foreach (var pid in new[] { plazaId, vigente.PlazaId ?? plazaId }.Distinct().Order())
            await ReglaSustitucion.BloquearPlazaAsync(db, inst, pid, ct);

        var original = vigente.VigenciaHasta;
        // cierre CONDICIONAL: solo prospera si el vigente sigue como lo leimos (gana el primero ante aplicaciones concurrentes)
        var cerrados = await db.Nombramientos
            .Where(n => n.Id == vigente.Id && n.InstitucionId == inst && n.VigenciaHasta == original)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.VigenciaHasta, (DateOnly?)sol.FechaEfectiva), ct);
        if (cerrados == 0) return ResultadoResolucionAccion.SinVigenteAlAplicar;                         // perdio la carrera

        // Inc 30: evaluada DESPUES de cerrar el vigente de la propia persona (su nombramiento no cuenta) y antes del alta.
        // La plaza destino ya quedo bloqueada arriba. En los rechazos el llamador revierte la tx (incluido el cierre del vigente).
        var veredicto = await ReglaSustitucion.EvaluarAsync(db, inst, plazaId, sol.PersonaId, sol.FechaEfectiva, sol.VigenciaHastaDestino, sol.Condicion, ct);
        if (veredicto == VeredictoSustitucion.CondicionNoInterina) return ResultadoResolucionAccion.SustitutoNoInterinoAlAplicar;
        if (veredicto == VeredictoSustitucion.ExcedeAusencia) return ResultadoResolucionAccion.SustitutoExcedeAusenciaAlAplicar;
        if (veredicto == VeredictoSustitucion.SustitutoSinRespaldo) return ResultadoResolucionAccion.PlazaConSustitutoAlAplicar;

        var nuevo = new Nombramiento
        {
            InstitucionId = inst, PersonaId = sol.PersonaId, Puesto = sol.Puesto, Clase = sol.Clase,
            Especialidad = sol.Especialidad, UnidadId = sol.UnidadId, Jornada = sol.Jornada, Condicion = sol.Condicion,
            NumeroAccionPersonal = sol.NumeroAccionPersonal, VigenciaDesde = sol.FechaEfectiva, VigenciaHasta = sol.VigenciaHastaDestino,
            PlazaId = sol.PlazaIdDestino, FechaCreacion = DateTimeOffset.UtcNow,
            EsSustitucion = veredicto == VeredictoSustitucion.Sustitucion,
            // La jornada catalogada es la de la plaza destino; si no la tiene y el texto no cambia, se conserva la del nombramiento anterior.
            JornadaId = plaza.JornadaId ?? (vigente.Jornada == sol.Jornada ? vigente.JornadaId : null),
        };
        db.Nombramientos.Add(nuevo);
        try
        {
            await db.SaveChangesAsync(ct); // las restricciones de exclusion rechazan el solape (persona) y la doble ocupacion (plaza) aqui
        }
        catch (Exception ex) when (Pg(ex) is { SqlState: PostgresErrorCodes.ExclusionViolation } pgex)
        {
            // Desambiguar por el nombre de la restriccion: doble ocupacion de la plaza vs. solape de la persona.
            // En ambos casos el llamador no hace commit y la tx se revierte (incluido el cierre del vigente).
            return pgex.ConstraintName switch
            {
                "ex_nombramiento_plaza_ocupacion" => ResultadoResolucionAccion.PlazaOcupadaAlAplicar,
                "ex_nombramiento_plaza_sustitucion" => ResultadoResolucionAccion.SustitutoTraslapadoAlAplicar,
                _ => ResultadoResolucionAccion.TraslapeAlAplicar,
            };
        }

        // Inc 38: si la persona cambio de categoria, sus acciones de escala vivas de otra categoria que rigen en la fecha efectiva o
        // despues se cancelan y sus filas se anulan; las que rigen antes conservan el tramo ganado (decision 2026-12-31).
        if (salarial is not null)
            await salarial.CancelarPorCambioCategoriaAsync(db, inst, sol.PersonaId, plaza.CategoriaSalarialId, sol.FechaEfectiva, usuarioId, ct);

        sol.NombramientoResultanteId = nuevo.Id;
        Registrar(inst, sol.Id, "accion_personal_aplicada", usuarioId,
            new
            {
                nombramientoAnteriorId = vigente.Id, nombramientoNuevoId = nuevo.Id,
                desde = sol.FechaEfectiva.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                puesto = sol.Puesto, clase = sol.Clase, unidadId = sol.UnidadId, jornada = sol.Jornada,
                condicion = sol.Condicion.ToString(), numeroAccionPersonal = sol.NumeroAccionPersonal,
                esSustitucion = nuevo.EsSustitucion,
            },
            valorAnterior: new
            {
                id = vigente.Id, puesto = vigente.Puesto, clase = vigente.Clase, unidadId = vigente.UnidadId,
                jornada = vigente.Jornada, condicion = vigente.Condicion.ToString(),
                desde = vigente.VigenciaDesde.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                hasta = original?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });
        _movimientoAplicado = new Carrera.MovimientoPersonal(inst, sol.PersonaId, Carrera.TipoMovimientoPersonal.Aplicacion, sol.FechaEfectiva, vigente.Id, nuevo.Id);
        return ResultadoResolucionAccion.Resuelta;
    }

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;

    /// <summary>
    /// Cancelacion condicional: solo prospera si la solicitud sigue EnAprobacion o PendienteEnviar (Inc 38) (la autorizacion del
    /// actor la resuelve el endpoint).
    /// </summary>
    public async Task<ResultadoResolucionAccion> CancelarAsync(long inst, long id, long usuarioId, CancellationToken ct = default,
        EstadoSolicitudAccion? estadoEsperado = null, string? motivo = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Fila de la accion bloqueada primero (revision T9, I-1): cancelar no pisa una aprobacion/aplicacion concurrente.
        var sol = await CargarBloqueadaAsync(inst, id, ct);
        if (sol is null) return ResultadoResolucionAccion.NoEncontrada;
        // TOCTOU (revision T8): con estadoEsperado, solo si sigue en el estado que el endpoint leyo al autorizar.
        if (estadoEsperado is { } esperado && sol.Estado != esperado) return ResultadoResolucionAccion.EstadoInvalido;
        // Revision T9 (I-2): una accion salarial FirmadaPendienteAplicar con un conflicto sin salida legal se cancela (con motivo).
        var pendienteSalarial = sol.Estado == EstadoSolicitudAccion.FirmadaPendienteAplicar && !string.IsNullOrWhiteSpace(motivo)
            && (await ClaseAsync(inst, sol.TipoAccionPersonalId, ct))?.EsSalarial() == true;
        if (sol.Estado is not (EstadoSolicitudAccion.EnAprobacion or EstadoSolicitudAccion.PendienteEnviar) && !pendienteSalarial)
            return ResultadoResolucionAccion.EstadoInvalido;
        var estadoAnterior = sol.Estado;
        sol.Estado = EstadoSolicitudAccion.Cancelada;
        sol.ResueltoPor = usuarioId;
        sol.FechaResolucion = DateTimeOffset.UtcNow;
        if (pendienteSalarial) sol.MotivoRechazo = motivo!.Trim();
        Registrar(inst, id, "accion_personal_cancelada", usuarioId, pendienteSalarial
            ? (object)new { estado = EstadoSolicitudAccion.Cancelada.ToString(), estadoAnterior = estadoAnterior.ToString() }
            : new { estado = EstadoSolicitudAccion.Cancelada.ToString() });
        await AnularSalarioAsync(inst, sol, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionAccion.Resuelta;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Envio a firmar de las acciones generadas por la escala (Inc 38). Nacen PendienteEnviar, sin pasos y con NivelActual 0.
    // ---------------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<PasoEnvio>> PasosDelTipoAsync(long inst, long tipoAccionId, CancellationToken ct = default) =>
        await (
            from t in db.TiposAccionPersonal.AsNoTracking()
            join p in db.PasosAprobacionTipo.AsNoTracking() on new { Id = t.TipoAprobacionId, t.InstitucionId } equals new { Id = p.TipoAprobacionId, p.InstitucionId }
            where t.InstitucionId == inst && t.Id == tipoAccionId
            orderby p.Orden, p.AprobadorPersonaId
            select new PasoEnvio(p.Orden, p.AprobadorPersonaId)).ToListAsync(ct);

    public async Task<bool> EnviarAsync(long inst, long id, IReadOnlyList<PasoEnvio> pasos, long usuarioId, long? solicitudFirmaId,
        CancellationToken ct = default)
    {
        if (pasos.Count == 0) throw new InvalidOperationException("El env\u00edo exige al menos un paso de aprobaci\u00f3n.");
        var estado = solicitudFirmaId is null ? EstadoSolicitudAccion.EnAprobacion : EstadoSolicitudAccion.EnFirma;
        var nivel = pasos.Min(p => p.Orden);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Transicion CONDICIONAL: ante dos envios concurrentes, el UPDATE bloquea la fila y solo el primero la encuentra PendienteEnviar.
        var n = await db.SolicitudesAccionPersonal
            .Where(x => x.InstitucionId == inst && x.Id == id && x.Estado == EstadoSolicitudAccion.PendienteEnviar)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Estado, estado)
                .SetProperty(x => x.NivelActual, nivel)
                .SetProperty(x => x.SolicitadoPor, usuarioId)
                .SetProperty(x => x.MotivoRechazo, (string?)null), ct);
        if (n == 0) return false;

        var escalaNumero = await db.SolicitudesAccionPersonal.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Id == id).Select(x => x.EscalaNumero).FirstAsync(ct);
        db.AprobacionesAccion.AddRange(pasos.Select(p => new AprobacionAccion
        {
            InstitucionId = inst, SolicitudId = id, Orden = p.Orden, AprobadorPersonaId = p.AprobadorPersonaId,
            Estado = EstadoPasoAprobacion.Pendiente,
        }));
        // Solo ids y numero de escala: nunca montos.
        Registrar(inst, id, "accion_personal_propuesta", usuarioId, new
        {
            escalaNumero,
            pasos = pasos.Select(p => new { orden = p.Orden, aprobadorPersonaId = p.AprobadorPersonaId }),
        });
        if (solicitudFirmaId is { } firma)
            Registrar(inst, id, "accion_personal_en_firma", usuarioId, new { solicitudFirmaId = firma, estado = estado.ToString() });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> MarcarNoEnviadaAsync(long inst, long id, string motivo, CancellationToken ct = default) =>
        await db.SolicitudesAccionPersonal
            .Where(x => x.InstitucionId == inst && x.Id == id && x.Estado == EstadoSolicitudAccion.PendienteEnviar)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.MotivoRechazo, motivo), ct) > 0;

    // ---------------------------------------------------------------------------------------------------------------
    // Firma digital por la cadena (Inc 14, 7.2). Solo se ejercen con Rubrica:Habilitado=true (el endpoint hace el gate).
    // ---------------------------------------------------------------------------------------------------------------

    public async Task<DatosFirmaAccion?> PrepararFirmaAsync(long inst, long tipoAccionId, long personaDestinoId, long? unidadDestinoId, CancellationToken ct = default)
    {
        var instNombre = await db.Instituciones.AsNoTracking()
            .Where(i => i.Id == inst).Select(i => i.Nombre).FirstOrDefaultAsync(ct);
        if (instNombre is null) return null;

        var destino = await db.Personas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.Id == personaDestinoId)
            .Select(p => new { p.Nombre, p.PrimerApellido, p.SegundoApellido }).FirstOrDefaultAsync(ct);
        if (destino is null) return null;

        string? unidadNombre = null;
        if (unidadDestinoId is { } uid)
            unidadNombre = await db.Unidades.AsNoTracking()
                .Where(u => u.InstitucionId == inst && u.Id == uid).Select(u => u.Nombre).FirstOrDefaultAsync(ct);

        // La cadena del TIPO (misma fuente y orden que el snapshot de CrearAsync).
        var pasos = await (
            from t in db.TiposAccionPersonal.AsNoTracking()
            join p in db.PasosAprobacionTipo.AsNoTracking() on new { Id = t.TipoAprobacionId, t.InstitucionId } equals new { Id = p.TipoAprobacionId, p.InstitucionId }
            where t.InstitucionId == inst && t.Id == tipoAccionId
            orderby p.Orden, p.AprobadorPersonaId
            select new PasoEnvio(p.Orden, p.AprobadorPersonaId)).ToListAsync(ct);

        var firmantes = await FirmantesAsync(inst, pasos, ct);

        var nombreDestino = string.Join(' ',
            new[] { destino.Nombre, destino.PrimerApellido, destino.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new DatosFirmaAccion(instNombre, nombreDestino, unidadNombre, firmantes);
    }

    public async Task<IReadOnlyList<FirmanteCadena>> FirmantesAsync(long inst, IReadOnlyList<PasoEnvio> pasos, CancellationToken ct = default)
    {
        var ids = pasos.Select(p => p.AprobadorPersonaId).Distinct().ToList();
        var personas = await db.Personas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Nombre, p.PrimerApellido, p.SegundoApellido, p.NumeroIdentificacion })
            .ToDictionaryAsync(p => p.Id, ct);

        // LEFT JOIN manual: un paso cuyo aprobador no existe o no tiene identificacion queda con Cedula null (el endpoint
        // lo rechaza sin crear el paquete). No se pre-excluye por tipo de identificacion: RUBRICA es el gate real.
        return pasos.Select(x =>
        {
            personas.TryGetValue(x.AprobadorPersonaId, out var per);
            var nombre = per is null ? "" : string.Join(' ',
                new[] { per.Nombre, per.PrimerApellido, per.SegundoApellido }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var cedula = string.IsNullOrWhiteSpace(per?.NumeroIdentificacion) ? null : per!.NumeroIdentificacion.Trim();
            return new FirmanteCadena(x.Orden, x.AprobadorPersonaId, nombre, cedula);
        }).ToList();
    }

    public async Task<bool> MarcarEnFirmaAsync(long inst, long id, long solicitudFirmaId, long usuarioId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await CargarBloqueadaAsync(inst, id, ct);
        if (sol is null || sol.Estado != EstadoSolicitudAccion.Solicitada) return false;
        sol.Estado = EstadoSolicitudAccion.EnFirma;
        // Bitacora que dispara la notificacion accion_personal_para_firma a los aprobadores de la cadena (T2).
        Registrar(inst, id, "accion_personal_en_firma", usuarioId, new { solicitudFirmaId, estado = EstadoSolicitudAccion.EnFirma.ToString() });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<ResultadoResolucionAccion> RechazarEnFirmaAsync(long inst, long id, long? personaAprobadoraId, long usuarioId, string motivo, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await CargarBloqueadaAsync(inst, id, ct);
        if (sol is null) return ResultadoResolucionAccion.NoEncontrada;
        if (sol.Estado != EstadoSolicitudAccion.EnFirma) return ResultadoResolucionAccion.EstadoInvalido;

        var ahora = DateTimeOffset.UtcNow;
        // Si quien rechaza es un firmante de la cadena, se marca su paso (trazabilidad); el admin (bypass) no esta en la cadena.
        var cadena = await db.AprobacionesAccion.Where(x => x.InstitucionId == inst && x.SolicitudId == id).ToListAsync(ct);
        // Clases salariales (revision final, I-1): sin bypass de administracion; con la fila bloqueada se exige un firmante de la
        // cadena que no sea la destinataria ni quien la envio.
        if ((await ClaseAsync(inst, sol.TipoAccionPersonalId, ct))?.EsSalarial() == true
            && (personaAprobadoraId is not { } firmante || firmante == sol.PersonaId || sol.SolicitadoPor == usuarioId
                || !cadena.Any(c => c.AprobadorPersonaId == firmante)))
            return ResultadoResolucionAccion.NoEsAprobador;
        var paso = cadena.FirstOrDefault(c => personaAprobadoraId is { } pid && c.AprobadorPersonaId == pid && c.Estado == EstadoPasoAprobacion.Pendiente);
        if (paso is not null)
        {
            paso.Estado = EstadoPasoAprobacion.Rechazado;
            paso.ResueltoPor = usuarioId;
            paso.Fecha = ahora;
            paso.Motivo = motivo;
        }
        sol.Estado = EstadoSolicitudAccion.Rechazada;
        sol.MotivoRechazo = motivo;
        sol.ResueltoPor = usuarioId;
        sol.FechaResolucion = ahora;
        Registrar(inst, id, "accion_personal_rechazada", usuarioId, new { estado = "Rechazada", motivo, origen = "firma" });
        await AnularSalarioAsync(inst, sol, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionAccion.Resuelta;
    }

    public Task<SolicitudFirma?> UltimaFirmaAccionAsync(long inst, long id, CancellationToken ct = default) =>
        db.SolicitudesFirma.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.EntidadTipo == EntidadFirma && x.EntidadId == id)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);

    // ---------------------------------------------------------------------------------------------------------------
    // Cierre de la firma de la resolucion (Inc 14, 7.2 + 12.1). El callback archivo el PDF firmado como Documento; aqui
    // se liga a la accion y se aplica el nombramiento. SIEMPRE conserva la resolucion firmada (no se puede "des-firmar").
    // ---------------------------------------------------------------------------------------------------------------

    public async Task<ResultadoResolucionAccion> CerrarFirmaCompletadaAsync(long inst, long id, long documentoFirmadoId, CancellationToken ct = default)
    {
        // Intento de aplicar (en su propia tx): exito -> Aprobada + documento ligado; si no, estado invalido o un conflicto.
        var r = await IntentarAplicarAsync(inst, id, usuarioId: null, documentoFirmadoId, EstadoSolicitudAccion.EnFirma, ct);
        if (r is ResultadoResolucionAccion.Resuelta or ResultadoResolucionAccion.NoEncontrada or ResultadoResolucionAccion.EstadoInvalido)
            return r;
        // Conflicto al aplicar: la firma ya esta archivada. Se liga el documento y se deja FirmadaPendienteAplicar (avisa a RH),
        // sin perder la resolucion firmada; RH resuelve el conflicto afuera y re-aplica. NUNCA lanza (el llamador no devuelve 500).
        await MarcarPendienteAplicarAsync(inst, id, documentoFirmadoId, r, usuarioId: null, EstadoSolicitudAccion.EnFirma, ct);
        return r;
    }

    public async Task<ResultadoResolucionAccion> ReaplicarNombramientoAsync(long inst, long id, long usuarioId, CancellationToken ct = default)
    {
        // RH re-aplica tras resolver el conflicto afuera. El documento ya quedo ligado en el cierre; no se vuelve a ligar.
        var r = await IntentarAplicarAsync(inst, id, usuarioId, documentoFirmadoId: null, EstadoSolicitudAccion.FirmadaPendienteAplicar, ct);
        if (r is ResultadoResolucionAccion.Resuelta or ResultadoResolucionAccion.NoEncontrada or ResultadoResolucionAccion.EstadoInvalido)
            return r;
        // Vuelve a chocar: se mantiene FirmadaPendienteAplicar con el nuevo motivo.
        await MarcarPendienteAplicarAsync(inst, id, documentoFirmadoId: null, r, usuarioId, EstadoSolicitudAccion.FirmadaPendienteAplicar, ct);
        return r;
    }

    public async Task<ResultadoResolucionAccion> CerrarFirmaNoCompletadaAsync(long inst, long id, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await CargarBloqueadaAsync(inst, id, ct);
        if (sol is null) return ResultadoResolucionAccion.NoEncontrada;
        if (sol.Estado != EstadoSolicitudAccion.EnFirma) return ResultadoResolucionAccion.EstadoInvalido; // idempotencia / carrera
        const string motivo = "La firma digital de la resoluci\u00f3n no se complet\u00f3.";
        var ahora = DateTimeOffset.UtcNow;
        sol.Estado = EstadoSolicitudAccion.Rechazada;
        sol.MotivoRechazo = motivo;
        sol.FechaResolucion = ahora; // actor = sistema (ResueltoPor nulo): el callback no trae JWT
        // Bitacora propia (NO accion_personal_rechazada, que notificaria accion_personal_resuelta): dispara firma_no_completada.
        Registrar(inst, id, "accion_personal_firma_no_completada", null,
            new { estado = EstadoSolicitudAccion.Rechazada.ToString(), motivo });
        await AnularSalarioAsync(inst, sol, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ResultadoResolucionAccion.Resuelta;
    }

    /// <summary>
    /// Intenta aplicar el nombramiento en su PROPIA transaccion. Exito -> accion Aprobada (liga el documento si viene,
    /// ResueltoPor=actor, FechaResolucion) y commit. Conflicto -> revierte TODO (incluido el cierre condicional del vigente
    /// que <see cref="AplicarAsync"/> pudo ejecutar) y limpia el tracker; devuelve el conflicto para que el llamador registre
    /// el estado pendiente en una tx limpia. Solo actua si la accion esta en <paramref name="estadoEsperado"/> (idempotencia).
    /// </summary>
    private async Task<ResultadoResolucionAccion> IntentarAplicarAsync(long inst, long id, long? usuarioId, long? documentoFirmadoId,
        EstadoSolicitudAccion estadoEsperado, CancellationToken ct)
    {
        ResultadoResolucionAccion resultado;
        var aplicada = false;
        Carrera.MovimientoPersonal? movimientoAplicado = null;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var sol = await CargarBloqueadaAsync(inst, id, ct);
            if (sol is null) return ResultadoResolucionAccion.NoEncontrada;
            if (sol.Estado != estadoEsperado) return ResultadoResolucionAccion.EstadoInvalido;

            // Inc 38 (revision T9, I-3): en las clases salariales un error de base NO clasificado (bloqueo mutuo, unicidad, FK,
            // trigger) no escapa como 500: se revierte el intento y la accion queda FirmadaPendienteAplicar con un motivo generico
            // (sin montos ni SQL). Las demas clases conservan su comportamiento.
            var esSalarial = (await ClaseAsync(inst, sol.TipoAccionPersonalId, ct))?.EsSalarial() == true;
            try
            {
                resultado = await AplicarAsync(inst, sol, usuarioId, ct);
                var movimiento = TomarMovimiento();
                if (resultado == ResultadoResolucionAccion.Resuelta)
                {
                    if (documentoFirmadoId is { } doc) sol.ResolucionDocumentoId = doc;
                    sol.Estado = EstadoSolicitudAccion.Aprobada;
                    sol.ResueltoPor = usuarioId;
                    sol.FechaResolucion = DateTimeOffset.UtcNow;
                    sol.MotivoRechazo = null; // se resolvio: limpia un conflicto previo
                    await db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    aplicada = true; // lo que siga al commit NO puede convertir la aplicacion en ErrorInternoAlAplicar
                    movimientoAplicado = movimiento;
                }
            }
            catch (Exception ex) when (esSalarial && ex is not OperationCanceledException)
            {
                logger?.LogError(ex, "Error no clasificado al aplicar la accion de personal {AccionId} de la institucion {InstitucionId}.", id, inst);
                TomarMovimiento();
                resultado = ResultadoResolucionAccion.ErrorInternoAlAplicar;
            }
            if (aplicada)
            {
                await RevisarCarreraAsync(movimientoAplicado, ct); // post-commit: registra y no lanza
                return ResultadoResolucionAccion.Resuelta;
            }
            try { await tx.RollbackAsync(ct); } // el intento fallido no deja rastro (el vigente sigue abierto)
            catch (Exception ex) when (esSalarial && ex is not OperationCanceledException)
            {
                logger?.LogError(ex, "No se pudo revertir el intento de aplicar la accion de personal {AccionId}.", id);
            }
        }
        db.ChangeTracker.Clear(); // descarta el nombramiento nuevo que AplicarAsync llego a trackear
        // Inc 38: la persona ya no estaba en la categoria de la fila el dia de rige_desde (cambio en o antes de rige) -> la accion
        // de escala ya no aplica: se cancela y su fila se anula
        // (en una tx limpia). El llamador no la deja FirmadaPendienteAplicar porque ya no esta en el estado esperado.
        if (resultado == ResultadoResolucionAccion.CategoriaCambiadaAlAplicar)
            await CancelarPorCategoriaAsync(inst, id, usuarioId, documentoFirmadoId, estadoEsperado, ct);
        return resultado;
    }

    private async Task CancelarPorCategoriaAsync(long inst, long id, long? usuarioId, long? documentoFirmadoId,
        EstadoSolicitudAccion estadoEsperado, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await CargarBloqueadaAsync(inst, id, ct);
        if (sol is null || sol.Estado != estadoEsperado) return;
        if (documentoFirmadoId is { } doc) sol.ResolucionDocumentoId = doc; // la resolucion firmada se conserva
        sol.Estado = EstadoSolicitudAccion.Cancelada;
        sol.MotivoRechazo = AplicacionSalarioReconocido.MotivoCambioCategoria;
        sol.ResueltoPor = usuarioId;
        sol.FechaResolucion = DateTimeOffset.UtcNow;
        Registrar(inst, id, "accion_personal_cancelada", usuarioId, new
        {
            estado = EstadoSolicitudAccion.Cancelada.ToString(), motivo = AplicacionSalarioReconocido.MotivoCambioCategoria, origen = "cambio_categoria",
        });
        await AnularSalarioAsync(inst, sol, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Registra un conflicto de aplicacion en una tx LIMPIA: liga la resolucion firmada (si viene), deja la accion
    /// <c>FirmadaPendienteAplicar</c> con el motivo del conflicto y una bitacora que avisa a RH (<c>accion_personal_pendiente_aplicar</c>).
    /// No actua si la accion ya cambio de estado (carrera).
    /// </summary>
    private async Task MarcarPendienteAplicarAsync(long inst, long id, long? documentoFirmadoId, ResultadoResolucionAccion conflicto,
        long? usuarioId, EstadoSolicitudAccion estadoEsperado, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sol = await CargarBloqueadaAsync(inst, id, ct);
        if (sol is null || sol.Estado != estadoEsperado) return;
        if (documentoFirmadoId is { } doc) sol.ResolucionDocumentoId = doc;
        var motivo = MotivoConflicto(conflicto);
        sol.Estado = EstadoSolicitudAccion.FirmadaPendienteAplicar;
        sol.MotivoRechazo = motivo;
        Registrar(inst, id, "accion_personal_pendiente_aplicar", usuarioId, new
        {
            estado = EstadoSolicitudAccion.FirmadaPendienteAplicar.ToString(),
            conflicto = conflicto.ToString(), motivo, documentoFirmadoId,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Motivo (sin montos) del traslado a Global que no se aplica porque la persona cambió de categoría después de rige.</summary>
    public const string MotivoTrasladoConCambioCategoria =
        "La persona cambi\u00f3 de categor\u00eda despu\u00e9s de la fecha de rige: el traslado a salario global no se aplica hasta que se defina c\u00f3mo acotarlo al tramo ganado. Si no procede, cancele la acci\u00f3n con su motivo.";

    /// <summary>Motivo de la acción salarial cuya persona no tenía nombramiento vigente el día en que rige el aumento.</summary>
    public const string MotivoSinVigenteEnRige =
        "La persona no ten\u00eda nombramiento vigente el d\u00eda en que rige el aumento. Si no procede, cancele la acci\u00f3n con su motivo.";

    private static string MotivoConflicto(ResultadoResolucionAccion r) => r switch
    {
        ResultadoResolucionAccion.SinVigenteAlAplicar => "No hay nombramiento vigente a la fecha efectiva.",
        ResultadoResolucionAccion.RangoVacioAlAplicar => "La fecha efectiva deja un rango vac\u00edo en el nombramiento vigente.",
        ResultadoResolucionAccion.TraslapeAlAplicar => "El nombramiento resultante se traslapa con otro.",
        ResultadoResolucionAccion.PlazaInvalidaAlAplicar => "La plaza destino no existe, no est\u00e1 activa o no calza con el nombramiento.",
        ResultadoResolucionAccion.PlazaOcupadaAlAplicar => "La plaza destino ya est\u00e1 ocupada por un nombramiento vigente.",
        ResultadoResolucionAccion.SustitutoNoInterinoAlAplicar => "La plaza destino tiene al titular ausente: solo admite un nombramiento Interino como sustituci\u00f3n.",
        ResultadoResolucionAccion.PlazaConSustitutoAlAplicar => "La plaza destino tiene un sustituto vigente sin ausencia que lo respalde: primero se cierra al interino.",
        ResultadoResolucionAccion.SustitutoTraslapadoAlAplicar => "La plaza destino ya tiene un sustituto vigente en esas fechas.",
        ResultadoResolucionAccion.SustitutoExcedeAusenciaAlAplicar => "La ausencia del titular ya tiene fecha de reintegro: el sustituto debe terminar a m\u00e1s tardar ese d\u00eda.",
        ResultadoResolucionAccion.SalarioReconocidoNoEncontradoAlAplicar => "La acci\u00f3n no tiene un salario reconocido vigente: se anul\u00f3 o no existe.",
        ResultadoResolucionAccion.CategoriaCambiadaAlAplicar => AplicacionSalarioReconocido.MotivoCambioCategoria,
        ResultadoResolucionAccion.TrasladoGlobalConflictoAlAplicar =>
            "El traslado a salario global choca con los pluses o el perfil de pago de la persona: un plus incompatible o el perfil empieza en la fecha de rige o despu\u00e9s, ya tiene fin, o el perfil no es Compuesto.",
        ResultadoResolucionAccion.MismaPersonaAlAplicar =>
            "Quien envi\u00f3 la acci\u00f3n y quien la firm\u00f3 deben ser personas distintas, y ninguno puede ser la persona destinataria.",
        ResultadoResolucionAccion.TrasladoConCambioCategoriaAlAplicar => MotivoTrasladoConCambioCategoria,
        ResultadoResolucionAccion.SinVigenteEnRigeAlAplicar => MotivoSinVigenteEnRige,
        ResultadoResolucionAccion.ErrorInternoAlAplicar =>
            "No se pudo aplicar la acci\u00f3n por un error interno del sistema. Reintente con Aplicar; si persiste, avise a soporte.",
        _ => "No se pudo aplicar el nombramiento.",
    };

    private void Registrar(long inst, long id, string accion, long? usuarioId, object valor, object? valorAnterior = null) => db.Bitacora.Add(new Bitacora
    {
        InstitucionId = inst,
        UsuarioId = usuarioId,
        Accion = accion,
        Entidad = nameof(SolicitudAccionPersonal).ToLowerInvariant(),
        EntidadId = id.ToString(CultureInfo.InvariantCulture),
        ValorAnterior = valorAnterior is null ? null : JsonSerializer.Serialize(valorAnterior),
        ValorNuevo = JsonSerializer.Serialize(valor),
        Fecha = DateTimeOffset.UtcNow,
    });
}
