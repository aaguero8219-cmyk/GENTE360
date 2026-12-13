using Gente360.Dominio.Comun;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Vacaciones;

/// <summary>Resultado del backfill. <c>Negativos</c>: personas cuyo saldo por periodo quedo en rojo (valor negativo, suma de los periodos en rojo).</summary>
public sealed record ReporteBackfill(int PersonasConPeriodos, int BoletasConvertidas, IReadOnlyList<(long PersonaId, decimal Negativo)> Negativos);

/// <summary>
/// Lleva al modelo de periodos las boletas de vacaciones anteriores al libro de movimientos (sin filas de dias): materializa los periodos
/// de cada persona con programa y reconstruye, por boleta, sus <see cref="DiaVacaciones"/> (un dia habil por fecha del rango, fraccion 1,
/// ajustado para que la suma sea EXACTAMENTE el <c>DiasHabiles</c> historico) y, si estaba Solicitada/Aprobada, sus movimientos de Consumo
/// asignados en FIFO (viejo a nuevo; el sobrante va al periodo en curso con saldo negativo PERMITIDO). Rechazadas/Canceladas solo reciben
/// los dias, sin movimientos. Idempotente: una boleta que ya tiene dias (de un backfill previo o creada con el modelo nuevo) no se toca.
/// El <paramref name="db"/> debe venir con el contexto de la institucion (RLS); se ejecuta una institucion por llamada.
/// </summary>
public sealed class BackfillVacacionesPeriodos(Gente360DbContext db, ISaldoVacacionesServicio saldos, IFeriadoRepositorio feriados, IReloj reloj)
{
    public async Task<ReporteBackfill> EjecutarAsync(long inst, bool dryRun, CancellationToken ct = default)
    {
        var hoy = reloj.HoyCR();
        var personas = await db.Personas.AsNoTracking()
            .Where(p => p.InstitucionId == inst && p.ProgramaVacacionesId != null)
            .OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var conPeriodos = 0;
        var convertidas = 0;
        var negativos = new List<(long, decimal)>();
        try
        {
            foreach (var personaId in personas)
            {
                var saldo = await saldos.CalcularAsync(inst, personaId, hoy, ct); // materializa y asegura los periodos
                if (!saldo.TienePrograma || saldo.Periodos.Count == 0) continue;
                conPeriodos++;

                var periodos = saldo.Periodos.OrderBy(p => p.AnioOrdinal).ToList();
                var disponible = periodos.ToDictionary(p => p.PeriodoId, p => p.Disponible);
                var ultimo = periodos[^1].PeriodoId;

                var pendientes = await db.SolicitudesVacaciones
                    .Where(s => s.InstitucionId == inst && s.PersonaId == personaId && s.Tipo == TipoBoleta.Madre
                        && !db.DiasVacaciones.Any(d => d.InstitucionId == inst && d.SolicitudId == s.Id))
                    .OrderBy(s => s.FechaDesde).ThenBy(s => s.Id).ToListAsync(ct);

                foreach (var b in pendientes)
                {
                    var festivos = await feriados.FechasActivasAsync(inst, b.FechaDesde.Year, b.FechaHasta.Year, ct);
                    var dias = DiasDeBoleta(b, festivos);
                    if (dias.Count == 0) continue;

                    var consume = b.Estado is EstadoSolicitud.Solicitada or EstadoSolicitud.Aprobada;
                    // Las rechazadas/canceladas se asignan contra una copia: llevan los dias, pero no mueven el saldo.
                    var trabajo = consume ? disponible : new Dictionary<long, decimal>(disponible);
                    var fifo = AsignadorFifo.Asignar(
                        periodos.Select(p => new SaldoPeriodoFifo(p.PeriodoId, trabajo[p.PeriodoId], p.PeriodoId == ultimo)).ToList(),
                        dias, permitirNegativo: true);
                    foreach (var a in fifo.Asignaciones) trabajo[a.PeriodoId] -= a.Fraccion;

                    // El FIFO puede dar dos trozos del mismo dia al mismo periodo (saldo parcial + sobrante negativo): se funden (indice unico).
                    db.DiasVacaciones.AddRange(fifo.Asignaciones.GroupBy(a => (a.Fecha, a.PeriodoId)).Select(g => new DiaVacaciones
                    {
                        InstitucionId = inst, SolicitudId = b.Id, Fecha = g.Key.Fecha, Fraccion = g.Sum(x => x.Fraccion), PeriodoId = g.Key.PeriodoId,
                    }));
                    if (consume)
                        db.MovimientosVacaciones.AddRange(fifo.Asignaciones.GroupBy(a => a.PeriodoId).Select(g => new MovimientoVacaciones
                        {
                            InstitucionId = inst, PeriodoId = g.Key, SolicitudId = b.Id, Tipo = TipoMovimiento.Consumo,
                            Dias = g.Sum(x => x.Fraccion), Fecha = b.FechaCreacion, CreadoPor = b.SolicitadoPor,
                        }));
                    convertidas++;
                }
                await db.SaveChangesAsync(ct);

                var enRojo = disponible.Values.Where(v => v < 0m).Sum();
                if (enRojo < 0m) negativos.Add((personaId, enRojo));
            }

            if (dryRun) await tx.RollbackAsync(ct);
            else await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
        if (dryRun) db.ChangeTracker.Clear();
        return new ReporteBackfill(conPeriodos, convertidas, negativos);
    }

    /// <summary>
    /// Dias de la boleta cuya suma es EXACTAMENTE DiasHabiles: los dias lun-vie sin feriado del rango (fraccion 1); si hay menos de los
    /// historicos (feriados cargados despues) se completan con los feriados de lun-vie; un residuo fraccionario cae en el ultimo dia
    /// (medio dia); si DiasHabiles es menor que los dias del rango se recorta desde el final.
    /// </summary>
    internal static List<(DateOnly Fecha, decimal Fraccion)> DiasDeBoleta(SolicitudVacaciones b, IReadOnlySet<DateOnly> festivos)
    {
        var habiles = new List<DateOnly>();
        var feriadosLV = new List<DateOnly>();
        for (var n = b.FechaDesde.DayNumber; n <= b.FechaHasta.DayNumber; n++)
        {
            var f = DateOnly.FromDayNumber(n);
            if (f.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            (festivos.Contains(f) ? feriadosLV : habiles).Add(f);
        }
        var candidatos = habiles.Concat(feriadosLV).ToList();
        if (habiles.Count >= b.DiasHabiles) candidatos = habiles;
        candidatos.Sort();

        var res = new List<(DateOnly, decimal)>();
        var resto = b.DiasHabiles;
        foreach (var f in candidatos)
        {
            if (resto <= 0m) break;
            var fr = Math.Min(1m, resto);
            res.Add((f, fr));
            resto -= fr;
        }
        // Sin dias candidatos suficientes (rango corto): el residuo se agrega a la ultima fecha para preservar el total.
        if (resto > 0m)
        {
            if (res.Count == 0) res.Add((b.FechaDesde, resto));
            else res[^1] = (res[^1].Item1, res[^1].Item2 + resto);
        }
        return res;
    }
}
