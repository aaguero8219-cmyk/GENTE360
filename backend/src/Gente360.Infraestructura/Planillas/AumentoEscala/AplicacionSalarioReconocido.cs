using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Infraestructura.Planillas.AumentoEscala;

/// <summary>
/// Aplicación de una acción de personal de escala (Inc 38, §7.4): escribe en los dos esquemas sobre la transacción abierta de
/// <see cref="Gente360DbContext"/> (<see cref="TransaccionCompartida"/>). La bitácora va al contexto general y se confirma con él.
/// </summary>
public interface IAplicacionSalarioReconocido
{
    /// <summary>
    /// Requiere transacción abierta en <paramref name="general"/>. No crea nombramiento. Marca <c>aplicado_en</c> de la fila de la
    /// acción y, en el traslado a Global, cierra los pluses incompatibles y el perfil Compuesto y crea el perfil Global. Devuelve un
    /// conflicto sin escribir lo que pueda prever; si la BD rechaza algo, el llamador debe revertir la transacción. Bitácora
    /// <c>accion_personal_salario_aplicado</c> (ids, sin montos) agregada al contexto general (la guarda el llamador).
    /// </summary>
    Task<ResultadoResolucionAccion> AplicarAsync(Gente360DbContext general, long inst, SolicitudAccionPersonal sol, long? usuarioId, CancellationToken ct);

    /// <summary>Anula (<c>anulado_en</c>) la fila viva no aplicada de la acción; no hace nada si no hay. Requiere transacción abierta.</summary>
    Task AnularAsync(Gente360DbContext general, long inst, long accionId, CancellationToken ct);

    /// <summary>
    /// Tras aplicar un movimiento con fecha efectiva <paramref name="fechaCambio"/>: cancela las acciones salariales vivas no
    /// aplicadas (salvo <c>EnFirma</c>) de la persona en otra categoría cuya fila rige en <paramref name="fechaCambio"/> o después,
    /// y anula sus filas. Las que rigen antes del cambio se conservan (tramo ganado, decisión del usuario del 31 de diciembre de
    /// 2026). Requiere transacción abierta; la bitácora la guarda el llamador.
    /// </summary>
    Task CancelarPorCambioCategoriaAsync(Gente360DbContext general, long inst, long personaId, long? categoriaNueva, DateOnly fechaCambio, long? usuarioId, CancellationToken ct);

    /// <summary>
    /// Tras un alta directa de nombramiento con vigencia desde <paramref name="fechaCambio"/> (sin acción de personal): acota al
    /// tramo ganado los traslados a Global ya aplicados de la persona cuya permanencia terminó por un cambio de categoría (§7.3).
    /// No cancela acciones (las pendientes deciden al aplicarse). Requiere transacción abierta; toma el candado de la persona; la
    /// bitácora la guarda el llamador.
    /// </summary>
    Task AcotarPorCambioCategoriaAsync(Gente360DbContext general, long inst, long personaId, DateOnly fechaCambio, long? usuarioId, CancellationToken ct);
}

public sealed class AplicacionSalarioReconocido : IAplicacionSalarioReconocido
{
    /// <summary>Motivo con que se cancela la acción salarial cuando la persona cambió de categoría.</summary>
    public const string MotivoCambioCategoria = "La persona cambi\u00f3 de categor\u00eda salarial; la acci\u00f3n se anul\u00f3.";

    /// <summary>
    /// Motivo (sin montos) de la fila ya aplicada que se anula al revertirse: la persona no estaba en esa categoria en la fecha de
    /// rige (cambio de categoria en o antes de rige; decision del usuario del 1 de enero de 2027). La accion sigue Aprobada.
    /// </summary>
    public const string MotivoReversion =
        "La persona no estaba en esta categor\u00eda salarial en la fecha de rige (cambio de categor\u00eda en o antes de esa fecha); el aumento se revirti\u00f3.";

    private const string Entidad = "solicitudaccionpersonal";

    public async Task<ResultadoResolucionAccion> AplicarAsync(Gente360DbContext general, long inst, SolicitudAccionPersonal sol, long? usuarioId,
        CancellationToken ct)
    {
        // (1) planillas sobre la misma conexion y transaccion; (2) candado por persona (misma llave que la regla del salario global).
        await using var planillas = await TransaccionCompartida.PlanillasAsync(general, ct);
        await BloqueosPlanilla.BloquearPersonaAsync(planillas, inst, sol.PersonaId, ct);

        // (3) la fila de la accion, bloqueada.
        var fila = (await planillas.SalariosReconocidos
            .FromSqlInterpolated($"SELECT * FROM planilla.salario_reconocido WHERE institucion_id = {inst} AND accion_id = {sol.Id} ORDER BY id DESC LIMIT 1 FOR UPDATE")
            .AsNoTracking().ToListAsync(ct)).FirstOrDefault();
        if (fila is null || fila.AnuladoEn is not null) return ResultadoResolucionAccion.SalarioReconocidoNoEncontradoAlAplicar;
        if (fila.AplicadoEn is not null) return ResultadoResolucionAccion.EstadoInvalido;

        // (4) el nombramiento VIGENTE EN rige_desde y la categoria de su plaza. Decision del usuario (2026-12-31), tramo ganado: lo
        // que importa es si la persona estaba en la categoria de la fila el dia en que rige el aumento. Un cambio de categoria
        // posterior (aunque ya este aplicado, y aunque luego vuelva a la categoria: X -> Y -> X) no impide aplicarla; la fila
        // cuenta solo en [rige_desde, dia del cambio) porque el lector corta la permanencia ahi. Un cambio con fecha <= rige_desde
        // deja en rige un nombramiento de otra categoria: la accion se anula como antes (CategoriaCambiadaAlAplicar).
        var rigeFila = fila.RigeDesde;
        var enRige = await (
            from n in general.Nombramientos.AsNoTracking()
            where n.InstitucionId == inst && n.PersonaId == sol.PersonaId && n.VigenciaDesde <= rigeFila
                && (n.VigenciaHasta == null || n.VigenciaHasta > rigeFila)
            orderby n.VigenciaDesde descending, n.Id descending
            select new
            {
                n.Id,
                Categoria = general.Plazas.Where(p => p.InstitucionId == inst && p.Id == n.PlazaId).Select(p => p.CategoriaSalarialId).FirstOrDefault(),
            }).FirstOrDefaultAsync(ct);
        if (enRige is null) return ResultadoResolucionAccion.SinVigenteEnRigeAlAplicar;
        if (enRige.Categoria != fila.CategoriaSalarialId) return ResultadoResolucionAccion.CategoriaCambiadaAlAplicar;
        // Decision del usuario (2026-12-31, opcion a): el traslado a Global se ACOTA al tramo ganado. Si la persona ya cambio de
        // categoria despues de rige (orden 1: el ascenso se registro antes de aplicar el traslado), el traslado se escribe igual y,
        // en esta misma transaccion, se acota a [rige, fin) con la restitucion desde fin (AcotarTrasladoAsync). Si la categoria del
        // nombramiento sucesor no se puede establecer (N-1), se aplica sin acotar y queda constancia.
        DateOnly? finTramo = null;
        (string Codigo, long NombramientoId)? sinAcotar = null;
        if (fila.Resultado == ResultadoAumento.AumentoConTraslado)
        {
            var tramos = await TramosAsync(general, inst, sol.PersonaId, ct);
            finTramo = FinPorCambioCategoria(tramos, enRige.Id, fila.CategoriaSalarialId);
            if (finTramo is { } f && (sinAcotar = await MotivoNoAcotarAsync(general, inst, tramos, fila, enRige.Id, enRige.Id, f, ct)) is not null)
                finTramo = null;
        }

        var ahora = DateTimeOffset.UtcNow;
        var cerrados = new List<long>();
        long? perfilId = null, perfilAnteriorId = null;
        Acotamiento? acotado = null;
        if (fila.Resultado == ResultadoAumento.AumentoConTraslado)
        {
            // (5) proponente = quien envio; resuelve = el ultimo firmante (clave: su usuario; RUBRICA: el usuario de su persona).
            var propuestoPor = sol.SolicitadoPor;
            var resueltoPor = await UltimoFirmanteAsync(general, inst, sol.Id, ct);
            if (resueltoPor is not { } resuelve || resuelve == propuestoPor) return ResultadoResolucionAccion.MismaPersonaAlAplicar;
            var personaResuelve = await general.Usuarios.AsNoTracking().Where(u => u.Id == resuelve).Select(u => u.PersonaId).FirstOrDefaultAsync(ct);
            if (personaResuelve == sol.PersonaId) return ResultadoResolucionAccion.MismaPersonaAlAplicar;
            // Revision T9 (M-3): tambien por PERSONA, no solo por usuario (dos cuentas de la misma persona no separan deberes).
            var personaPropone = await general.Usuarios.AsNoTracking().Where(u => u.Id == propuestoPor).Select(u => u.PersonaId).FirstOrDefaultAsync(ct);
            if (personaResuelve is not null && personaResuelve == personaPropone) return ResultadoResolucionAccion.MismaPersonaAlAplicar;

            var rige = fila.RigeDesde;
            var componentes = await planillas.ComponentesPersona
                .FromSqlInterpolated($@"SELECT * FROM planilla.componente_persona
                    WHERE institucion_id = {inst} AND persona_id = {sol.PersonaId} AND estado = 'Aprobado'
                      AND (vigente_hasta IS NULL OR vigente_hasta > {rige}) ORDER BY id FOR UPDATE")
                .AsTracking().ToListAsync(ct);
            var perfiles = await planillas.PerfilesPago
                .FromSqlInterpolated($@"SELECT * FROM planilla.perfil_pago
                    WHERE institucion_id = {inst} AND persona_id = {sol.PersonaId} AND estado = 'Aprobado'
                      AND vigente_desde <= {rige} AND (vigente_hasta IS NULL OR vigente_hasta > {rige}) ORDER BY id FOR UPDATE")
                .AsTracking().ToListAsync(ct);

            // Se cierran solo los pluses que no admiten el salario global (concepto vigente en rige_desde con PermiteSalarioGlobal = false)
            // o cuyo plus no tiene concepto (diseno §11 bis 2); los compatibles siguen.
            var plusIds = componentes.Select(c => c.PlusId).Distinct().ToList();
            var conceptos = await planillas.Pluses.AsNoTracking()
                .Where(p => p.InstitucionId == inst && plusIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.ConceptoId, ct);
            var conceptoIds = conceptos.Values.OfType<long>().Distinct().ToList();
            var versiones = await planillas.ConceptoVersiones.AsNoTracking()
                .Where(v => v.InstitucionId == inst && conceptoIds.Contains(v.ConceptoId) && v.Estado == EstadoPropuesta.Aprobado)
                .ToListAsync(ct);
            var aCerrar = componentes.Where(c =>
                !conceptos.TryGetValue(c.PlusId, out var concepto) || concepto is not { } cid
                || ConceptoVersion.VigenteEn(versiones.Where(v => v.ConceptoId == cid), rige) is { PermiteSalarioGlobal: false }).ToList();

            // Revision T9 (M-2): un plus con concepto pero SIN version aprobada vigente en rige no se sabe si admite el global:
            // no se deja abierto en silencio, se falla cerrado.
            var sinVersion = componentes.Any(c => conceptos.TryGetValue(c.PlusId, out var concepto) && concepto is { } cid
                && ConceptoVersion.VigenteEn(versiones.Where(v => v.ConceptoId == cid), rige) is null);

            var perfil = perfiles.FirstOrDefault();
            if (sinVersion || perfil is null || perfiles.Count != 1 || perfil.Esquema != EsquemaSalarial.Compuesto
                || perfil.VigenteDesde >= rige || perfil.VigenteHasta is not null
                || aCerrar.Any(c => c.VigenteDesde >= rige || c.VigenteHasta is not null))
                return ResultadoResolucionAccion.TrasladoGlobalConflictoAlAplicar;

            foreach (var c in aCerrar)
            {
                c.VigenteHasta = rige;
                cerrados.Add(c.Id);
            }
            perfil.VigenteHasta = rige;
            var global = new PerfilPago
            {
                InstitucionId = inst, PersonaId = sol.PersonaId, Esquema = EsquemaSalarial.Global, VigenteDesde = rige,
                Estado = EstadoPropuesta.Aprobado, PropuestoPor = propuestoPor, ResueltoPor = resuelve, PropuestoEn = ahora, ResueltoEn = ahora,
                Respaldo = "Acci\u00f3n de personal AP-" + sol.Id.ToString(CultureInfo.InvariantCulture),
            };
            try
            {
                // (7) Dos guardados: primero los cierres (el Compuesto deja de solaparse) y despues el Global; la exclusion
                // ex_perfil_pago_sin_solape se evalua fila a fila y EF no garantiza el orden entre updates e inserts de un mismo lote.
                await planillas.SaveChangesAsync(ct);
                planillas.PerfilesPago.Add(global);
                await planillas.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (Pg(ex) is { } pgex
                && pgex.SqlState is PostgresErrorCodes.CheckViolation or PostgresErrorCodes.ExclusionViolation)
            {
                return EsMismaPersona(pgex) ? ResultadoResolucionAccion.MismaPersonaAlAplicar : ResultadoResolucionAccion.TrasladoGlobalConflictoAlAplicar;
            }
            perfilId = global.Id;
            perfilAnteriorId = perfil.Id;
            // Los rechazos de la BD por el resolutor se registran como conflicto dentro de la rutina (SAVEPOINT), no tumban la accion.
            if (finTramo is { } fin)
                acotado = await AcotarTrasladoAsync(planillas, inst, sol.PersonaId, sol.Id, rige, perfil.Id, global.Id, [.. cerrados], fin, false, usuarioId, ct);
        }

        // (6) la fila pasa a aplicada (condicional: sigue viva y sin aplicar).
        // En el traslado fija tambien su vinculo (perfiles y pluses cerrados) y, si ya se acoto, restituido_desde. Siempre fija el
        // nombramiento vigente en rige con el que se aplico: la reversion lo compara (revision C-1, plaza reclasificada en sitio).
        var aplicadoEn = ahora;
        long[]? vinculoCerrados = perfilId is null ? null : [.. cerrados];
        DateOnly? restituidoDesde = acotado is null ? null : finTramo;
        var marcadas = await planillas.Database.ExecuteSqlInterpolatedAsync($@"UPDATE planilla.salario_reconocido SET aplicado_en = {aplicadoEn}, aplicado_por = {usuarioId},
                nombramiento_aplicado_id = {enRige.Id}, perfil_anterior_id = {perfilAnteriorId}, perfil_global_id = {perfilId}, componentes_cerrados = {vinculoCerrados}, restituido_desde = {restituidoDesde}
            WHERE id = {fila.Id} AND institucion_id = {inst} AND accion_id = {sol.Id} AND aplicado_en IS NULL AND anulado_en IS NULL", ct);
        if (marcadas == 0) return ResultadoResolucionAccion.EstadoInvalido;
        if (acotado is not null) RegistrarAcotamiento(general, inst, sol.Id, fila.Id, finTramo!.Value, acotado, "aplicacion", usuarioId);
        if (sinAcotar is { } omitido)
            await RegistrarOmisionAsync(general, inst, fila, "accion_personal_traslado_no_acotado", omitido.Codigo, omitido.NombramientoId, usuarioId, ct);

        // (8) bitacora: solo ids y codigos, nunca montos.
        Registrar(general, inst, sol.Id, "accion_personal_salario_aplicado", usuarioId, new
        {
            salarioReconocidoId = fila.Id, escalaId = fila.EscalaId, resultado = fila.Resultado.ToString(),
            componentesCerrados = cerrados, perfilId,
        });
        return ResultadoResolucionAccion.Resuelta;
    }

    public async Task AnularAsync(Gente360DbContext general, long inst, long accionId, CancellationToken ct)
    {
        await using var planillas = await TransaccionCompartida.PlanillasAsync(general, ct);
        var ahora = DateTimeOffset.UtcNow;
        await planillas.Database.ExecuteSqlInterpolatedAsync($@"UPDATE planilla.salario_reconocido SET anulado_en = {ahora}
            WHERE institucion_id = {inst} AND accion_id = {accionId} AND aplicado_en IS NULL AND anulado_en IS NULL", ct);
    }

    public async Task CancelarPorCambioCategoriaAsync(Gente360DbContext general, long inst, long personaId, long? categoriaNueva, DateOnly fechaCambio,
        long? usuarioId, CancellationToken ct)
    {
        await using var planillas = await TransaccionCompartida.PlanillasAsync(general, ct);
        await BloqueosPlanilla.BloquearPersonaAsync(planillas, inst, personaId, ct);
        // Decision del usuario (2026-12-31), tramo ganado: solo se cancelan las filas que rigen el dia del cambio o despues
        // (la persona nunca estuvo en esa categoria en su rige_desde). Las que rigen antes del cambio siguen vivas: su accion se
        // puede enviar, firmar y aplicar, y la fila cuenta en [rige_desde, fechaCambio). Las aplicadas nunca se tocan.
        var filas = await planillas.SalariosReconocidos.AsNoTracking()
            .Where(r => r.InstitucionId == inst && r.PersonaId == personaId && r.AplicadoEn == null && r.AnuladoEn == null
                && (categoriaNueva == null || r.CategoriaSalarialId != categoriaNueva) && r.RigeDesde >= fechaCambio)
            .Select(r => new { r.Id, r.AccionId }).ToListAsync(ct);
        if (filas.Count > 0) await CancelarFilasAsync(general, planillas, inst, filas.Select(f => (f.Id, f.AccionId)).ToList(), usuarioId, ct);

        // Orden 2 (decision del usuario, 2026-12-31, opcion a): traslados a Global YA aplicados cuya permanencia termino por un
        // cambio de categoria se acotan al tramo ganado [rige, fin) en esta misma transaccion (fin derivado de cada traslado).
        await AcotarTrasladosAplicadosAsync(general, planillas, inst, personaId, fechaCambio, usuarioId, ct);
    }

    public async Task AcotarPorCambioCategoriaAsync(Gente360DbContext general, long inst, long personaId, DateOnly fechaCambio, long? usuarioId,
        CancellationToken ct)
    {
        await using var planillas = await TransaccionCompartida.PlanillasAsync(general, ct);
        await BloqueosPlanilla.BloquearPersonaAsync(planillas, inst, personaId, ct);
        await AcotarTrasladosAplicadosAsync(general, planillas, inst, personaId, fechaCambio, usuarioId, ct);
    }

    private static async Task CancelarFilasAsync(Gente360DbContext general, PlanillasDbContext planillas, long inst,
        List<(long Id, long AccionId)> filas, long? usuarioId, CancellationToken ct)
    {
        var vivas = new[]
        {
            EstadoSolicitudAccion.PendienteEnviar, EstadoSolicitudAccion.Solicitada, EstadoSolicitudAccion.EnAprobacion,
            EstadoSolicitudAccion.FirmadaPendienteAplicar,
        };
        var terminales = new[] { EstadoSolicitudAccion.Rechazada, EstadoSolicitudAccion.Cancelada };
        var ahora = DateTimeOffset.UtcNow;

        // Revision T9, ronda 2 (orden de bloqueo sin ciclos): aqui ya se tiene la PERSONA, y el orden global es accion -> persona.
        // Esperar la fila de otra accion invertiria el orden (la aplicacion salarial de esa accion la tiene y espera a la persona):
        // se toman SIN esperar (FOR UPDATE SKIP LOCKED, por id) y solo se cancelan las obtenidas. Una saltada es la que alguien
        // resuelve en este momento: si es su aplicacion, al obtener la persona lee el nombramiento ya confirmado y decide por el
        // vigente en rige_desde: con el cambio en o antes de rige se cancela sola (CategoriaCambiadaAlAplicar); con el cambio
        // posterior no es candidata a este barrido (tramo ganado). Si es otra resolucion, la aplicacion posterior decide igual.
        var accionIds = filas.Select(f => f.AccionId).Distinct().OrderBy(x => x).ToArray();
        var obtenidas = (await general.SolicitudesAccionPersonal
                .FromSqlInterpolated($@"SELECT * FROM solicitud_accion_personal
                    WHERE institucion_id = {inst} AND id = ANY({accionIds}) ORDER BY id FOR UPDATE SKIP LOCKED")
                .AsNoTracking().Select(s => new { s.Id, s.Estado }).ToListAsync(ct))
            .ToDictionary(s => s.Id, s => s.Estado);

        foreach (var f in filas)
        {
            if (!obtenidas.TryGetValue(f.AccionId, out var estado)) continue; // bloqueada por otra sesion: no se toca
            // EnFirma: el paquete de RUBRICA sigue en curso; al aplicarse vera el cambio en o antes de rige (CategoriaCambiadaAlAplicar).
            var cancelada = vivas.Contains(estado) && await general.SolicitudesAccionPersonal
                .Where(s => s.InstitucionId == inst && s.Id == f.AccionId && vivas.Contains(s.Estado))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Estado, EstadoSolicitudAccion.Cancelada)
                    .SetProperty(x => x.MotivoRechazo, MotivoCambioCategoria)
                    .SetProperty(x => x.ResueltoPor, usuarioId)
                    .SetProperty(x => x.FechaResolucion, ahora), ct) > 0;
            var huerfana = !cancelada && terminales.Contains(estado);
            if (!cancelada && !huerfana) continue;
            await planillas.Database.ExecuteSqlInterpolatedAsync($@"UPDATE planilla.salario_reconocido SET anulado_en = {ahora}
                WHERE id = {f.Id} AND institucion_id = {inst} AND aplicado_en IS NULL AND anulado_en IS NULL", ct);
            if (cancelada)
                Registrar(general, inst, f.AccionId, "accion_personal_cancelada", usuarioId, new
                {
                    estado = EstadoSolicitudAccion.Cancelada.ToString(), motivo = MotivoCambioCategoria, origen = "cambio_categoria",
                });
        }
    }

    /// <summary>Resultado de acotar un traslado (solo ids y codigos, nunca montos).</summary>
    private sealed record Acotamiento(long? PerfilContinuacionId, List<object> ComponentesRestituidos, List<object> Conflictos);

    /// <summary>Nombramientos de la persona con la categoria de su plaza (misma fuente que el lector).</summary>
    private static Task<List<TramoNombramiento>> TramosAsync(Gente360DbContext general, long inst, long personaId, CancellationToken ct) =>
        (from n in general.Nombramientos.AsNoTracking()
         where n.InstitucionId == inst && n.PersonaId == personaId
         select new TramoNombramiento(n.Id, n.VigenciaDesde, n.VigenciaHasta,
             general.Plazas.Where(p => p.InstitucionId == inst && p.Id == n.PlazaId).Select(p => p.CategoriaSalarialId).FirstOrDefault()))
        .ToListAsync(ct);

    /// <summary>
    /// Fin del tramo ganado por CAMBIO DE CATEGORIA: el fin de la permanencia del nombramiento vigente en rige, solo si ahi empieza
    /// un nombramiento de otra categoria (un cese, un hueco o un fin fijo sin sucesor no acotan el traslado). Null si no hay cambio.
    /// </summary>
    private static DateOnly? FinPorCambioCategoria(IReadOnlyList<TramoNombramiento> tramos, long nombramientoEnRige, long categoria) =>
        PermanenciaCategoria.Fin(tramos, nombramientoEnRige) is { } fin
        && tramos.Any(t => t.Desde == fin && t.CategoriaSalarialId != categoria)
            ? fin
            : null;

    /// <summary>
    /// La plaza del nombramiento tuvo una reclasificacion o un cambio de presupuesto registrado despues de crearse el nombramiento:
    /// la categoria que hoy dice la plaza puede no ser la que tenia la persona (re-revision N-1). Cuenta cualquiera de esos
    /// movimientos, aunque no haya cambiado la categoria: la duda siempre se resuelve a favor de no anular ni acotar.
    /// </summary>
    private static Task<bool> PlazaCambiadaDespuesAsync(Gente360DbContext general, long inst, long nombramientoId, CancellationToken ct) =>
        general.Nombramientos.AsNoTracking().AnyAsync(n => n.InstitucionId == inst && n.Id == nombramientoId
            && general.MovimientosPlaza.Any(m => m.InstitucionId == inst && m.PlazaId == n.PlazaId
                && (m.Tipo == TipoMovimientoPlaza.Reclasificacion || m.Tipo == TipoMovimientoPlaza.CambioPresupuesto)
                && m.FechaCreacion >= n.FechaCreacion), ct);

    /// <summary>
    /// Por que no se puede acotar en <paramref name="fin"/> (codigo y nombramiento dudoso), o null si se puede: la categoria del
    /// nombramiento en rige o la del sucesor no se puede establecer. El nombramiento con que se aplico la fila no se cuestiona: la
    /// aplicacion ya comprobo que su categoria era la de la fila.
    /// </summary>
    private static async Task<(string Codigo, long NombramientoId)?> MotivoNoAcotarAsync(Gente360DbContext general, long inst,
        IReadOnlyList<TramoNombramiento> tramos, SalarioReconocido fila, long enRigeId, long aplicadoCon, DateOnly fin, CancellationToken ct)
    {
        if (enRigeId != aplicadoCon && await PlazaCambiadaDespuesAsync(general, inst, enRigeId, ct)) return ("categoria_de_plaza_cambiada", enRigeId);
        var sucesor = tramos.Where(t => t.Desde == fin && t.CategoriaSalarialId != fila.CategoriaSalarialId).MaxBy(t => t.Id)!;
        if (sucesor.CategoriaSalarialId is null) return ("categoria_sucesora_no_determinada", sucesor.Id);
        return await PlazaCambiadaDespuesAsync(general, inst, sucesor.Id, ct) ? ("categoria_de_plaza_sucesora_cambiada", sucesor.Id) : null;
    }

    /// <summary>
    /// Barrido del orden 2 (tras un movimiento de accion de personal o un alta directa de nombramiento, con la persona bloqueada).
    /// Para cada fila APLICADA y viva de la persona:
    /// - Si el nombramiento vigente en su rige_desde es OTRO que aquel con el que la fila se aplico y es de OTRA categoria (cambio
    ///   de categoria en o antes de rige: la persona nunca estuvo en esa categoria en la fecha del aumento), la fila se REVIERTE
    ///   (decision del usuario del 1 de enero de 2027): primero se anula con motivo propio (la BD solo deja anular el Global de un
    ///   traslado cuya fila ya esta anulada) y, si es un traslado a Global, su Global se anula y desde rige vuelven a regir el
    ///   perfil anterior y los pluses cerrados. La accion de personal sigue Aprobada; el motivo queda en la fila y en bitacora.
    ///   Una fila sin efecto en perfiles (Aumento, SinCambio, Congelado) solo se anula: no toca perfiles ni pluses.
    /// - Si es el MISMO nombramiento pero su plaza hoy dice otra categoria, la plaza se reclasifico en sitio (revision C-1): no hubo
    ///   cambio de categoria de la persona; no se revierte ni se acota, solo queda constancia (una vez por fila).
    /// - Si la categoria en rige no se puede establecer (re-revision N-1: plaza sin clasificar, nombramiento sin plaza, o plaza
    ///   reclasificada o con cambio de presupuesto registrado despues de crearse el nombramiento), no se revierte: anular es
    ///   irreversible. Lo mismo vale para acotar, mirando ademas el nombramiento sucesor. Queda constancia, una vez por codigo.
    /// - Si es un traslado cuya permanencia termino despues por un cambio de categoria, se acota en SU fin derivado
    ///   (FinPorCambioCategoria), no en la fecha del movimiento: asi el resultado es el de la regla, igual al del orden 1, y un
    ///   movimiento posterior repara un cambio que entro sin barrido.
    /// Un cese o un hueco (sin nombramiento en rige, o reingreso en otra categoria tras el hueco) no revierte ni acota: solo aviso.
    /// </summary>
    private static async Task AcotarTrasladosAplicadosAsync(Gente360DbContext general, PlanillasDbContext planillas, long inst, long personaId,
        DateOnly fechaCambio, long? usuarioId, CancellationToken ct)
    {
        // Ya se tiene la persona: las filas de salario van despues (orden global accion -> persona -> salario -> componentes/perfil).
        var candidatas = await planillas.SalariosReconocidos
            .FromSqlInterpolated($@"SELECT * FROM planilla.salario_reconocido
                WHERE institucion_id = {inst} AND persona_id = {personaId} AND aplicado_en IS NOT NULL AND anulado_en IS NULL
                  AND (resultado <> 'AumentoConTraslado' OR (restituido_desde IS NULL AND perfil_global_id IS NOT NULL))
                ORDER BY id FOR UPDATE")
            .AsNoTracking().ToListAsync(ct);
        if (candidatas.Count == 0) return;

        var tramos = await TramosAsync(general, inst, personaId, ct);
        foreach (var fila in candidatas)
        {
            var traslado = fila.Resultado == ResultadoAumento.AumentoConTraslado;
            var enRige = tramos.Where(t => t.Desde <= fila.RigeDesde && (t.Hasta is null || t.Hasta > fila.RigeDesde))
                .OrderByDescending(t => t.Desde).ThenByDescending(t => t.Id).FirstOrDefault();
            var aplicadoCon = fila.NombramientoAplicadoId ?? fila.NombramientoId;
            if (enRige is not null && enRige.CategoriaSalarialId != fila.CategoriaSalarialId)
            {
                var duda = enRige.CategoriaSalarialId is null ? "categoria_no_determinada"
                    : enRige.Id == aplicadoCon || await PlazaCambiadaDespuesAsync(general, inst, enRige.Id, ct) ? "categoria_de_plaza_cambiada"
                    : null;
                if (duda is not null)
                {
                    await RegistrarOmisionAsync(general, inst, fila, "accion_personal_salario_no_revertido", duda, enRige.Id, usuarioId, ct);
                    continue;
                }
                var ahora = DateTimeOffset.UtcNow;
                await planillas.Database.ExecuteSqlInterpolatedAsync($@"UPDATE planilla.salario_reconocido SET anulado_en = {ahora},
                        motivo_anulacion = {MotivoReversion}
                    WHERE id = {fila.Id} AND institucion_id = {inst} AND aplicado_en IS NOT NULL AND anulado_en IS NULL", ct);
                var revertido = traslado
                    ? await AcotarTrasladoAsync(planillas, inst, personaId, fila.AccionId, fila.RigeDesde, fila.PerfilAnteriorId!.Value,
                        fila.PerfilGlobalId!.Value, fila.ComponentesCerrados ?? [], fila.RigeDesde, true, usuarioId, ct)
                    : null;
                Registrar(general, inst, fila.AccionId, "accion_personal_salario_revertido", usuarioId, new
                {
                    salarioReconocidoId = fila.Id, resultado = fila.Resultado.ToString(), nombramientoEnRigeId = enRige.Id,
                    nombramientoEnRigeDesde = enRige.Desde.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    fechaMovimiento = fechaCambio.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), codigo = "cambio_categoria_en_o_antes_de_rige",
                    perfilGlobalId = traslado ? fila.PerfilGlobalId : null, perfilContinuacionId = revertido?.PerfilContinuacionId,
                    componentesRestituidos = revertido?.ComponentesRestituidos, conflictos = revertido?.Conflictos,
                });
                continue;
            }
            if (!traslado || enRige is null || FinPorCambioCategoria(tramos, enRige.Id, fila.CategoriaSalarialId) is not { } fin) continue;
            if (await MotivoNoAcotarAsync(general, inst, tramos, fila, enRige.Id, aplicadoCon, fin, ct) is { } omitido)
            {
                await RegistrarOmisionAsync(general, inst, fila, "accion_personal_traslado_no_acotado", omitido.Codigo, omitido.NombramientoId, usuarioId, ct);
                continue;
            }

            var acotado = await AcotarTrasladoAsync(planillas, inst, personaId, fila.AccionId, fila.RigeDesde, fila.PerfilAnteriorId!.Value,
                fila.PerfilGlobalId!.Value, fila.ComponentesCerrados ?? [], fin, false, usuarioId, ct);
            await planillas.Database.ExecuteSqlInterpolatedAsync($@"UPDATE planilla.salario_reconocido SET restituido_desde = {fin}
                WHERE id = {fila.Id} AND institucion_id = {inst} AND restituido_desde IS NULL", ct);
            RegistrarAcotamiento(general, inst, fila.AccionId, fila.Id, fin, acotado, "cambio_categoria", usuarioId);
        }
    }

    /// <summary>
    /// Acota un traslado a Global al tramo ganado [rige, fin): cierra en fin el perfil Global del traslado y, desde fin, restituye lo
    /// que la persona tenia antes del traslado con filas de CONTINUACION (mismos valores que la fila cerrada). Las continuaciones
    /// nacen Aprobadas SOLO porque copian una fila ya aprobada, con su mismo proponente y su mismo resolutor (no se salta la
    /// segregacion de la aprobacion de componentes); no se inventa pago ni se agrega nada para la categoria nueva. El traslado solo
    /// cierra pluses y perfil abiertos (si no, choca al aplicar), asi que cada continuacion tambien queda abierta.
    /// Orden (revision I-1): primero el Global; si sigue cubriendo fin (cerrado a mano despues, o la BD rechazo el cierre) no se
    /// restituye ningun plus (no convive un plus incompatible con un Global vigente). Nada registrado se pisa: cada continuacion
    /// que no procede queda como conflicto en la bitacora (ids y codigo, sin montos). Un rechazo del trigger impedir_resolver_propio
    /// (el resolutor original hoy es la persona) se contiene en un SAVEPOINT y se registra como resolutor_es_la_persona: nunca
    /// tumba la accion ni el movimiento (revision I-2). Requiere la persona bloqueada; toma componentes y perfil FOR UPDATE por id.
    /// </summary>
    /// <remarks>
    /// Con <paramref name="revertir"/> (fin = rige, la persona no estaba en la categoria en la fecha de rige): en vez de cerrar el
    /// Global en fin, lo ANULA (estado Anulado, una sola vez, con motivo sin montos; trigger proteger_perfil_pago), de modo que no
    /// rige en ninguna fecha, y las continuaciones del perfil anterior y de los pluses rigen desde rige sin hueco ni traslape. Un
    /// perfil de pago aprobado solo se anula por esta via. Mismas reglas de conflicto que el acote.
    /// </remarks>
    private static async Task<Acotamiento> AcotarTrasladoAsync(PlanillasDbContext planillas, long inst, long personaId, long accionId,
        DateOnly rige, long perfilAnteriorId, long perfilGlobalId, long[] cerrados, DateOnly fin, bool revertir, long? usuarioId, CancellationToken ct)
    {
        var ordenados = cerrados.Distinct().Order().ToArray();
        await planillas.Database.ExecuteSqlInterpolatedAsync($@"SELECT id FROM planilla.componente_persona
            WHERE institucion_id = {inst} AND persona_id = {personaId} AND id = ANY({ordenados}) ORDER BY id FOR UPDATE", ct);
        long[] perfilesIds = [.. new[] { perfilAnteriorId, perfilGlobalId }.Order()];
        await planillas.Database.ExecuteSqlInterpolatedAsync($@"SELECT id FROM planilla.perfil_pago
            WHERE institucion_id = {inst} AND persona_id = {personaId} AND id = ANY({perfilesIds}) ORDER BY id FOR UPDATE", ct);

        var restituidos = new List<object>();
        var conflictos = new List<object>();

        // (1) El Global primero: se acota en fin o, al revertir, se anula (solo si sigue como lo dejo el traslado: abierto).
        var ahora = DateTimeOffset.UtcNow;
        var motivoGlobal = MotivoAnulacionGlobal(accionId);
        var acotados = await ProtegidoAsync(planillas, () => revertir
            ? planillas.Database.ExecuteSqlInterpolatedAsync($@"UPDATE planilla.perfil_pago SET estado = 'Anulado', anulado_en = {ahora},
                    anulado_por = {usuarioId}, motivo_anulacion = {motivoGlobal}
                WHERE id = {perfilGlobalId} AND institucion_id = {inst} AND persona_id = {personaId} AND estado = 'Aprobado'
                  AND vigente_desde = {rige} AND vigente_hasta IS NULL", ct)
            : planillas.Database.ExecuteSqlInterpolatedAsync($@"UPDATE planilla.perfil_pago SET vigente_hasta = {fin}
                WHERE id = {perfilGlobalId} AND institucion_id = {inst} AND persona_id = {personaId} AND estado = 'Aprobado'
                  AND vigente_desde < {fin} AND vigente_hasta IS NULL", ct), ct);
        if (acotados is null) conflictos.Add(new { perfilId = perfilGlobalId, codigo = "resolutor_es_la_persona" });
        else if (acotados == 0) conflictos.Add(new { perfilId = perfilGlobalId, codigo = "perfil_global_modificado" });
        // Con el Global ya acotado (o cerrado antes de fin): sigue rigiendo en fin algun perfil Global aprobado de la persona
        var globalEnFin = await Existe(planillas, $@"SELECT 1 FROM planilla.perfil_pago g
            WHERE g.institucion_id = {inst} AND g.persona_id = {personaId} AND g.estado = 'Aprobado' AND g.esquema = 'Global'
              AND g.vigente_desde <= {fin} AND (g.vigente_hasta IS NULL OR g.vigente_hasta > {fin})", ct);
        if (globalEnFin)
        {
            foreach (var origen in ordenados) conflictos.Add(new { componenteId = origen, codigo = "componente_choca_con_global" });
            return new Acotamiento(null, restituidos, conflictos);
        }

        // (2) Los pluses que cerro el traslado.
        foreach (var origen in ordenados)
        {
            if (!await Existe(planillas, $@"SELECT 1 FROM planilla.componente_persona c WHERE c.id = {origen} AND c.institucion_id = {inst}
                    AND c.persona_id = {personaId} AND c.estado = 'Aprobado' AND c.vigente_hasta = {rige}", ct))
            {
                conflictos.Add(new { componenteId = origen, codigo = "componente_origen_invalido" });
                continue;
            }
            var respaldo = Respaldo(origen, accionId, fin, revertir);
            var nuevo = await ProtegidoAsync(planillas, async () => (await planillas.Database.SqlQuery<long>($@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad,
                    monto, respaldo, vigente_desde, vigente_hasta, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
                SELECT c.institucion_id, c.persona_id, c.plus_id, c.cantidad, c.monto, {respaldo}, {fin}, NULL, 'Aprobado',
                       c.propuesto_por, c.propuesto_en, c.resuelto_por, c.resuelto_en
                FROM planilla.componente_persona c
                WHERE c.id = {origen} AND c.institucion_id = {inst} AND c.persona_id = {personaId}
                  AND NOT EXISTS (SELECT 1 FROM planilla.componente_persona o
                      WHERE o.institucion_id = {inst} AND o.persona_id = {personaId} AND o.plus_id = c.plus_id AND o.estado = 'Aprobado'
                        AND (o.vigente_hasta IS NULL OR o.vigente_hasta > {fin}))
                RETURNING id AS ""Value""").ToListAsync(ct)).FirstOrDefault(), ct);
            if (nuevo is null) conflictos.Add(new { componenteId = origen, codigo = "resolutor_es_la_persona" });
            else if (nuevo != 0) restituidos.Add(new { origen, continuacion = nuevo });
            else conflictos.Add(new { componenteId = origen, codigo = "componente_traslapado" });
        }

        // (3) El perfil anterior. Con el Global cerrado por el traslado no puede haber otro perfil aprobado posterior
        // (ex_perfil_pago_sin_solape): perfil_traslapado es defensivo y aparece si RH cerro el Global antes de fin y registro otro.
        long? perfilContinuacion = null;
        if (!await Existe(planillas, $@"SELECT 1 FROM planilla.perfil_pago a WHERE a.id = {perfilAnteriorId} AND a.institucion_id = {inst}
                AND a.persona_id = {personaId} AND a.estado = 'Aprobado' AND a.vigente_hasta = {rige}", ct))
            conflictos.Add(new { perfilId = perfilAnteriorId, codigo = "perfil_origen_invalido" });
        else
        {
            var respaldo = Respaldo(perfilAnteriorId, accionId, fin, revertir);
            var nuevo = await ProtegidoAsync(planillas, async () => (await planillas.Database.SqlQuery<long>($@"INSERT INTO planilla.perfil_pago (institucion_id, persona_id, esquema, respaldo,
                    vigente_desde, vigente_hasta, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
                SELECT a.institucion_id, a.persona_id, a.esquema, {respaldo}, {fin}, NULL, 'Aprobado', a.propuesto_por, a.propuesto_en,
                       a.resuelto_por, a.resuelto_en
                FROM planilla.perfil_pago a
                WHERE a.id = {perfilAnteriorId} AND a.institucion_id = {inst} AND a.persona_id = {personaId}
                  AND NOT EXISTS (SELECT 1 FROM planilla.perfil_pago o
                      WHERE o.institucion_id = {inst} AND o.persona_id = {personaId} AND o.estado = 'Aprobado'
                        AND (o.vigente_hasta IS NULL OR o.vigente_hasta > {fin}))
                RETURNING id AS ""Value""").ToListAsync(ct)).FirstOrDefault(), ct);
            if (nuevo is null) conflictos.Add(new { perfilId = perfilAnteriorId, codigo = "resolutor_es_la_persona" });
            else if (nuevo != 0) perfilContinuacion = nuevo;
            else conflictos.Add(new { perfilId = perfilAnteriorId, codigo = "perfil_traslapado" });
        }
        return new Acotamiento(perfilContinuacion, restituidos, conflictos);
    }

    private static async Task<bool> Existe(PlanillasDbContext planillas, FormattableString sql, CancellationToken ct) =>
        (await planillas.Database.SqlQuery<int>(FormattableStringFactory.Create("SELECT count(*)::int AS \"Value\" FROM (" + sql.Format + ") x",
            sql.GetArguments())).ToListAsync(ct)).Single() > 0;

    /// <summary>
    /// Ejecuta una escritura de la restitucion dentro de un SAVEPOINT: si el trigger impedir_resolver_propio la rechaza (el
    /// resolutor de la fila original hoy esta ligado a la persona) vuelve al savepoint y devuelve null; la transaccion sigue viva.
    /// Cualquier otro error se propaga (el llamador revierte).
    /// </summary>
    private static async Task<T?> ProtegidoAsync<T>(PlanillasDbContext planillas, Func<Task<T>> escritura, CancellationToken ct) where T : struct
    {
        await planillas.Database.ExecuteSqlRawAsync("SAVEPOINT acotar_traslado", ct);
        try
        {
            var r = await escritura();
            await planillas.Database.ExecuteSqlRawAsync("RELEASE SAVEPOINT acotar_traslado", ct);
            return r;
        }
        catch (Exception ex) when (Pg(ex) is { } pgex && EsMismaPersona(pgex) && pgex.ConstraintName is null)
        {
            await planillas.Database.ExecuteSqlRawAsync("ROLLBACK TO SAVEPOINT acotar_traslado", ct);
            await planillas.Database.ExecuteSqlRawAsync("RELEASE SAVEPOINT acotar_traslado", ct);
            return null;
        }
    }

    private static string MotivoAnulacionGlobal(long accionId) =>
        "Reversi\u00f3n del traslado a salario global de la acci\u00f3n de personal AP-" + accionId.ToString(CultureInfo.InvariantCulture)
        + ": la persona no estaba en esa categor\u00eda salarial en la fecha de rige.";

    private static string Respaldo(long origen, long accionId, DateOnly fin, bool revertir) =>
        "Continuaci\u00f3n del registro " + origen.ToString(CultureInfo.InvariantCulture) + " desde "
        + fin.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + (revertir ? " (reversi\u00f3n del traslado" : " (tramo ganado")
        + ", acci\u00f3n de personal AP-"
        + accionId.ToString(CultureInfo.InvariantCulture) + ")";

    private static void RegistrarAcotamiento(Gente360DbContext general, long inst, long accionId, long salarioReconocidoId, DateOnly fin,
        Acotamiento a, string origen, long? usuarioId) =>
        Registrar(general, inst, accionId, "accion_personal_traslado_acotado", usuarioId, new
        {
            salarioReconocidoId, desde = fin.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), origen,
            perfilContinuacionId = a.PerfilContinuacionId, componentesRestituidos = a.ComponentesRestituidos, conflictos = a.Conflictos,
        });

    /// <summary>
    /// Constancia de que una fila aplicada no se revirtio o no se acoto (ids y codigo, sin montos): una sola vez por accion, tipo de
    /// constancia y codigo, aunque el barrido se repita.
    /// </summary>
    private static async Task RegistrarOmisionAsync(Gente360DbContext general, long inst, SalarioReconocido fila, string accion, string codigo,
        long nombramientoId, long? usuarioId, CancellationToken ct)
    {
        var entidadId = fila.AccionId.ToString(CultureInfo.InvariantCulture);
        var marca = "\"codigo\":\"" + codigo + "\"";
        if (await general.Bitacora.AsNoTracking().AnyAsync(b => b.InstitucionId == inst && b.Entidad == Entidad && b.EntidadId == entidadId
                && b.Accion == accion && b.ValorNuevo != null && b.ValorNuevo.Contains(marca), ct)) return;
        Registrar(general, inst, fila.AccionId, accion, usuarioId, new { salarioReconocidoId = fila.Id, nombramientoId, codigo });
    }

    /// <summary>
    /// Usuario del último firmante: el paso de mayor orden; dentro de él, el aprobado con <c>ResueltoPor</c> (cadena por clave). Si
    /// no hay, el usuario activo de menor id de la persona del paso de mayor (orden, aprobador) (RÚBRICA no marca pasos).
    /// </summary>
    private static async Task<long?> UltimoFirmanteAsync(Gente360DbContext general, long inst, long solicitudId, CancellationToken ct)
    {
        var pasos = await general.AprobacionesAccion.AsNoTracking()
            .Where(a => a.InstitucionId == inst && a.SolicitudId == solicitudId).ToListAsync(ct);
        if (pasos.Count == 0) return null;
        var ultimoOrden = pasos.Max(p => p.Orden);
        var delUltimo = pasos.Where(p => p.Orden == ultimoOrden).OrderByDescending(p => p.AprobadorPersonaId).ToList();
        if (delUltimo.FirstOrDefault(p => p.ResueltoPor is not null) is { ResueltoPor: { } usuario }) return usuario;
        var persona = delUltimo[0].AprobadorPersonaId;
        return await general.Usuarios.AsNoTracking()
            .Where(u => u.InstitucionId == inst && u.PersonaId == persona && u.Activo)
            .OrderBy(u => u.Id).Select(u => (long?)u.Id).FirstOrDefaultAsync(ct);
    }

    private static bool EsMismaPersona(PostgresException ex) =>
        ex.SqlState == PostgresErrorCodes.CheckViolation
        && ((ex.ConstraintName?.EndsWith("_dos_personas", StringComparison.Ordinal) ?? false)
            || ex.MessageText.Contains("propios datos", StringComparison.Ordinal));

    private static PostgresException? Pg(Exception ex) => ex as PostgresException ?? ex.InnerException as PostgresException;

    private static void Registrar(Gente360DbContext general, long inst, long id, string accion, long? usuarioId, object valor) =>
        general.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst, UsuarioId = usuarioId, Accion = accion, Entidad = Entidad,
            EntidadId = id.ToString(CultureInfo.InvariantCulture), ValorNuevo = JsonSerializer.Serialize(valor), Fecha = DateTimeOffset.UtcNow,
        });
}
