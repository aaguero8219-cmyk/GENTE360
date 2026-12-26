using System.Globalization;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Notificaciones;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gente360.Infraestructura.Carrera;

public enum TipoMovimientoPersonal { Aplicacion, Cese }

/// <summary>
/// Movimiento de personal que dispara la revision de carrera. Aplicacion: accion de personal aplicada (el nombramiento anterior
/// se cerro y el nuevo rige desde <paramref name="Rige"/>). Cese: la relacion termino en <paramref name="Rige"/> (primer dia SIN
/// relacion; el nombramiento cerrado es <paramref name="NombramientoAnteriorId"/>).
/// </summary>
public sealed record MovimientoPersonal(long InstitucionId, long PersonaId, TipoMovimientoPersonal Tipo, DateOnly Rige,
    long? NombramientoAnteriorId, long? NombramientoNuevoId);

internal sealed record TareaRevision(string Tipo, string Titulo, string Cuerpo);

public interface IRevisionPorMovimiento
{
    Task ProcesarAsync(MovimientoPersonal movimiento, CancellationToken ct);

    /// <summary>Igual que <see cref="ProcesarAsync"/> pero NUNCA lanza: un error de la revision no puede romper la accion de personal ni el cese.</summary>
    Task ProcesarSeguroAsync(MovimientoPersonal movimiento, CancellationToken ct);
}

/// <summary>
/// Revision de carrera profesional por movimientos de personal (Inc 27, T20; spec 5 y 11). Solo actua si el modo de la institucion es Completo.
/// Convencion de cierre: <c>UltimoDiaPago</c> es INCLUSIVO y el nombramiento/rige son exclusivos-contiguos, asi que "cerrar desde el rige" =
/// <c>UltimoDiaPago = rige - 1</c> y la novedad Baja rige desde <c>rige</c> (igual que CierreVencimientosCarrera: Baja = UltimoDiaPago + 1).
/// <list type="bullet">
/// <item>Cese: cierra TODOS los reconocimientos vigentes (FinRelacion) con su Baja.</item>
/// <item>Cambio de clase (ascenso/traslado): los reconocimientos cuyo titulo/capacitacion pasa a ser requisito de la clase nueva se cierran
/// (TituloRequisito) desde el rige con su Baja, y se avisa a RH (la "tarea" es una Notificacion in-app, el unico buzon del sistema).
/// Si la clase nueva no tiene requisito definido, solo se avisa para revision manual.</item>
/// <item>Cambio de proporcion de jornada: novedad Cambio por reconocimiento vigente (restatement ABSOLUTO: Puntos y Valor=Puntos x valor del
/// punto, Proporcion nueva; planilla paga Valor x Proporcion). Proporcion nueva &lt; 1/2 tiempo: no se aplica nada, se pide a RH resolver la continuidad.</item>
/// </list>
/// </summary>
public sealed class RevisionPorMovimiento(Gente360DbContext db, IReconocimientoRepositorio repo, INotificacionRepositorio notificaciones,
    ResolutorDestinatarios resolutor, IReloj reloj, ILogger<RevisionPorMovimiento>? log = null) : IRevisionPorMovimiento
{
    public const string TipoRevision = "carrera_revision_movimiento";
    public const string TipoContinuidad = "carrera_resolver_continuidad";
    private const decimal MedioTiempo = 0.5m;

    public async Task ProcesarSeguroAsync(MovimientoPersonal m, CancellationToken ct)
    {
        try { await ProcesarAsync(m, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            log?.LogError(ex, "Fallo la revision de carrera por movimiento (persona {Persona}); el movimiento no se afecta.", m.PersonaId);
            db.ChangeTracker.Clear();
        }
    }

    public async Task ProcesarAsync(MovimientoPersonal m, CancellationToken ct)
    {
        var inst = m.InstitucionId;
        var modo = await db.ParametrosCarrera.AsNoTracking().Where(p => p.InstitucionId == inst).Select(p => (ModoActivacionCarrera?)p.ModoActivacion).FirstOrDefaultAsync(ct);
        if (modo != ModoActivacionCarrera.Completo) return;

        var vigentes = await db.Reconocimientos.Where(r => r.InstitucionId == inst && r.PersonaId == m.PersonaId && r.Estado == EstadoReconocimiento.Vigente)
            .OrderBy(r => r.Id).ToListAsync(ct);
        if (vigentes.Count == 0) return;

        var anterior = m.NombramientoAnteriorId is { } a ? await db.Nombramientos.AsNoTracking().FirstOrDefaultAsync(n => n.InstitucionId == inst && n.Id == a, ct) : null;
        var proporcionAnterior = await ProporcionDeAsync(inst, anterior, ct);

        var tareas = new List<TareaRevision>();
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        if (m.Tipo == TipoMovimientoPersonal.Cese)
        {
            foreach (var r in vigentes) await CerrarConBajaAsync(r, CausaCierre.FinRelacion, m.Rige, proporcionAnterior ?? 1m, ct);
        }
        else
        {
            var nuevo = m.NombramientoNuevoId is { } n ? await db.Nombramientos.AsNoTracking().FirstOrDefaultAsync(x => x.InstitucionId == inst && x.Id == n, ct) : null;
            if (nuevo is not null)
            {
                var restantes = vigentes.ToList();
                if (anterior is not null && !string.Equals(anterior.Clase, nuevo.Clase, StringComparison.OrdinalIgnoreCase))
                    restantes = await RevisarCambioDeClaseAsync(m, nuevo, tareas, vigentes, proporcionAnterior ?? 1m, ct);
                var proporcionNueva = await ProporcionDeAsync(inst, nuevo, ct);
                if (proporcionAnterior is { } pa && proporcionNueva is { } pn && pa != pn)
                    await RevisarJornadaAsync(m, tareas, restantes, pn, ct);
            }
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        // Las tareas (notificaciones) van despues: NotificacionRepositorio abre su propia transaccion.
        foreach (var t in tareas) await CrearTareaAsync(m, t.Tipo, t.Titulo, t.Cuerpo, ct);
    }

    private async Task<List<ReconocimientoCarrera>> RevisarCambioDeClaseAsync(MovimientoPersonal m, Dominio.Expediente.Nombramiento nuevo, List<TareaRevision> tareas,
        List<ReconocimientoCarrera> vigentes, decimal proporcionBaja, CancellationToken ct)
    {
        var inst = m.InstitucionId;
        var clase = await db.ClasesPuesto.AsNoTracking().Where(c => c.InstitucionId == inst && (c.Codigo == nuevo.Clase || c.Nombre == nuevo.Clase))
            .OrderBy(c => c.Codigo == nuevo.Clase ? 0 : 1).FirstOrDefaultAsync(ct);
        var req = await EstudioCarrera.RequisitoDeClaseAsync(db, inst, clase, null, ct);

        var afectados = new List<(ReconocimientoCarrera R, string Nombre)>();
        var porRevisar = new List<string>();
        foreach (var r in vigentes)
        {
            var (nombre, nivel) = await DatosAtestadoAsync(inst, r, ct);
            if (r.AtestadoTipo is not ("GradoAcademico" or "Capacitacion")) { porRevisar.Add(nombre); continue; }
            var a = new AtestadoEstudio(r.AtestadoTipo, r.AtestadoId ?? 0, nombre, nivel, null, OrigenFinanciamiento.Propio, null, true, null);
            switch (EvaluadorRequisitos.EsRequisitoDelPuesto(req, a))
            {
                case true: afectados.Add((r, nombre)); break;
                case null: porRevisar.Add(nombre); break;
            }
        }

        foreach (var (r, _) in afectados) await CerrarConBajaAsync(r, CausaCierre.TituloRequisito, m.Rige, proporcionBaja, ct);
        var cerrados = afectados.Select(x => x.R.Id).ToHashSet();

        if (afectados.Count > 0 || porRevisar.Count > 0)
        {
            var inv = CultureInfo.InvariantCulture;
            var cuerpo = $"Movimiento de personal con rige {m.Rige.ToString("dd/MM/yyyy", inv)} (clase {nuevo.Clase}). ";
            if (afectados.Count > 0)
                cuerpo += "Atestados que pasan a ser requisito del puesto y se cerraron desde el rige: " + string.Join("; ", afectados.Select(x => x.Nombre)) + ". ";
            if (porRevisar.Count > 0)
                cuerpo += "Atestados por revisar manualmente (requisito no determinable): " + string.Join("; ", porRevisar) + ".";
            tareas.Add(new(TipoRevision, "Revisar puntos de carrera por movimiento de personal", cuerpo.Trim()));
        }
        return vigentes.Where(r => !cerrados.Contains(r.Id)).ToList();
    }

    private async Task RevisarJornadaAsync(MovimientoPersonal m, List<TareaRevision> tareas, List<ReconocimientoCarrera> restantes, decimal proporcionNueva, CancellationToken ct)
    {
        if (restantes.Count == 0) return;
        if (proporcionNueva < MedioTiempo)
        {
            // No se sigue en silencio: por debajo de medio tiempo no se cumple el requisito de jornada; RH debe resolver la continuidad.
            tareas.Add(new(TipoContinuidad, "Resolver continuidad de puntos de carrera: jornada inferior a medio tiempo",
                $"El movimiento con rige {m.Rige.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} deja a la persona con proporci\u00f3n de jornada " +
                $"{proporcionNueva.ToString("0.##", CultureInfo.InvariantCulture)} (< 1/2 tiempo). No se gener\u00f3 ninguna novedad: resuelva si los puntos contin\u00faan."));
            return;
        }
        foreach (var r in restantes)
        {
            var valor = r.Puntos * r.ValorPuntoSnapshot;
            var existe = await db.Novedades.AnyAsync(n => n.ReconocimientoId == r.Id && n.Tipo == TipoNovedad.Cambio && n.FechaEfectiva == m.Rige && n.Proporcion == proporcionNueva, ct);
            if (existe) continue;
            db.Novedades.Add(new NovedadCarrera
            {
                InstitucionId = r.InstitucionId, PersonaId = r.PersonaId, ReconocimientoId = r.Id, Tipo = TipoNovedad.Cambio,
                Puntos = r.Puntos, Valor = valor, Proporcion = proporcionNueva, FechaEfectiva = m.Rige, EstadoEntrega = Dominio.Carrera.EstadoEntrega.Pendiente,
            });
        }
    }

    private async Task CerrarConBajaAsync(ReconocimientoCarrera r, CausaCierre causa, DateOnly rige, decimal proporcion, CancellationToken ct)
    {
        if (!await repo.CerrarAsync(r.Id, causa, rige.AddDays(-1), ct)) return;
        if (await db.Novedades.AnyAsync(n => n.ReconocimientoId == r.Id && n.Tipo == TipoNovedad.Baja, ct)) return;
        db.Novedades.Add(new NovedadCarrera
        {
            InstitucionId = r.InstitucionId, PersonaId = r.PersonaId, ReconocimientoId = r.Id, Tipo = TipoNovedad.Baja,
            Puntos = r.Puntos, Valor = r.Puntos * r.ValorPuntoSnapshot, Proporcion = proporcion, FechaEfectiva = rige, EstadoEntrega = Dominio.Carrera.EstadoEntrega.Pendiente,
        });
    }

    /// <summary>
    /// Proporcion de la jornada del nombramiento: su JornadaId, o la de su plaza si el nombramiento no la trae (AplicarAsync copia solo el texto de la
    /// jornada, no el JornadaId; la plaza destino si la tiene catalogada).
    /// </summary>
    private async Task<decimal?> ProporcionDeAsync(long inst, Dominio.Expediente.Nombramiento? n, CancellationToken ct)
    {
        if (n is null) return null;
        var jornadaId = n.JornadaId;
        if (jornadaId is null && n.PlazaId is { } pid)
            jornadaId = await db.Plazas.AsNoTracking().Where(p => p.InstitucionId == inst && p.Id == pid).Select(p => p.JornadaId).FirstOrDefaultAsync(ct);
        return await ProporcionAsync(inst, jornadaId, ct);
    }

    private async Task<decimal?> ProporcionAsync(long inst, long? jornadaId, CancellationToken ct) =>
        jornadaId is { } j ? await db.Jornadas.AsNoTracking().Where(x => x.InstitucionId == inst && x.Id == j).Select(x => (decimal?)x.Proporcion).FirstOrDefaultAsync(ct) : null;

    private async Task<(string Nombre, NivelGrado? Nivel)> DatosAtestadoAsync(long inst, ReconocimientoCarrera r, CancellationToken ct)
    {
        if (r.AtestadoId is long id)
        {
            if (r.AtestadoTipo == "GradoAcademico")
            {
                var g = await (from x in db.GradosAcademicos.AsNoTracking()
                               join n in db.NivelesAcademicos.AsNoTracking() on x.NivelAcademicoId equals n.Id
                               where x.Id == id && x.InstitucionId == inst
                               select new { x.Titulo, NivelNombre = n.Nombre }).FirstOrDefaultAsync(ct);
                if (g is not null) return (g.Titulo, EvaluadorRequisitos.NivelGradoDesdeNombre(g.NivelNombre));
            }
            else if (r.AtestadoTipo == "Capacitacion")
            {
                var t = await db.Capacitaciones.AsNoTracking().Where(c => c.Id == id && c.InstitucionId == inst).Select(c => c.Nombre).FirstOrDefaultAsync(ct);
                if (!string.IsNullOrWhiteSpace(t)) return (t, null);
            }
        }
        return (r.ReferenciaAtestadoExterno ?? r.AtestadoTipo ?? "Atestado", null);
    }

    private async Task CrearTareaAsync(MovimientoPersonal m, string tipo, string titulo, string cuerpo, CancellationToken ct)
    {
        var espec = CatalogoTiposNotificacion.Para(tipo);
        if (espec is null) return;
        var destinos = new HashSet<long>();
        foreach (var regla in espec.Destinos.OfType<ReglaDestino.RolConPermiso>())
            foreach (var uid in await resolutor.ResolverAsync(m.InstitucionId, regla, "", "", ct)) destinos.Add(uid);
        foreach (var uid in destinos)
            await notificaciones.CrearSiAusenteAsync(m.InstitucionId, new Notificacion
            {
                InstitucionId = m.InstitucionId, UsuarioId = uid, Tipo = tipo, Severidad = espec.Severidad, Titulo = titulo, Cuerpo = cuerpo,
                Ruta = "/carrera", EntidadTipo = "persona", EntidadId = m.PersonaId.ToString(CultureInfo.InvariantCulture),
                ClaveDedup = $"carrera-mov:{tipo}:{m.PersonaId}:{m.Rige:yyyyMMdd}:{m.NombramientoNuevoId}:{uid}",
                FechaCreacion = reloj.AhoraCR().ToUniversalTime(),
            }, ct);
    }
}
