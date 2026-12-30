using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.ManualPuestos;

public enum VeredictoSustitucion { Ordinario, Sustitucion, CondicionNoInterina, SustitutoSinRespaldo, ExcedeAusencia }

/// <summary>
/// Regla de derivación de <see cref="Nombramiento.EsSustitucion"/> (spec Inc 30 §6.3 y §12.2–12.5). Se llama DENTRO de la
/// transacción del alta, antes del <c>Add</c>: bloquea la fila de la plaza (<c>FOR UPDATE</c>) para serializar contra otras
/// altas, ausencias y reintegros sobre la misma plaza. Las vigencias usan la convención semiabierta [desde, hasta).
/// </summary>
internal static class ReglaSustitucion
{
    /// <summary>Bloquea la fila de la plaza en la transacción en curso. Devuelve false si la plaza no existe en la institución.</summary>
    internal static async Task<bool> BloquearPlazaAsync(Gente360DbContext db, long inst, long plazaId, CancellationToken ct) =>
        (await db.Database
            .SqlQuery<long>($"SELECT id AS \"Value\" FROM plaza WHERE id = {plazaId} AND institucion_id = {inst} FOR UPDATE")
            .ToListAsync(ct)).Count == 1;

    /// <summary>
    /// Ausencia en <paramref name="fecha"/> de <paramref name="personaId"/> sobre la plaza (desde &lt;= F &lt;= hasta, ambos
    /// inclusivos; hasta nulo = abierta), o null. Si hubiera más de una (datos previos a la regla de no traslape) gana la de
    /// inicio más reciente. La condición "la persona tiene ordinario vigente en F" la verifica el llamador cuando aplica.
    /// </summary>
    internal static Task<AusenciaTitularPlaza?> AusenciaEnFechaAsync(Gente360DbContext db, long inst, long plazaId, long personaId, DateOnly fecha, CancellationToken ct) =>
        db.AusenciasTitularPlaza.AsNoTracking()
            .Where(a => a.InstitucionId == inst && a.PlazaId == plazaId && a.PersonaId == personaId
                && a.Desde <= fecha && (a.Hasta == null || fecha <= a.Hasta))
            .OrderByDescending(a => a.Desde).ThenByDescending(a => a.Id)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// Veredicto para un nombramiento nuevo [<paramref name="desde"/>, <paramref name="hasta"/>) de <paramref name="personaId"/>
    /// sobre la plaza. Si cubre una ausencia ya cerrada (<c>Hasta</c> = último día ausente; el titular regresa el día
    /// siguiente), el sustituto debe terminar a más tardar el día de regreso: <c>hasta</c> no nulo y
    /// <c>hasta &lt;= ausencia.Hasta + 1</c> (vigencia semiabierta), la misma frontera que exige el reintegro (un sustituto con
    /// <c>VigenciaHasta &gt; fecha de regreso</c> bloquea el reintegro); si no, <see cref="VeredictoSustitucion.ExcedeAusencia"/>.
    /// </summary>
    internal static async Task<VeredictoSustitucion> EvaluarAsync(Gente360DbContext db, long inst, long plazaId, long personaId,
        DateOnly desde, DateOnly? hasta, Condicion condicion, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("ReglaSustitucion.EvaluarAsync requiere una transacci\u00f3n abierta.");
        await BloquearPlazaAsync(db, inst, plazaId, ct); // idempotente si el llamador ya la bloqueo en esta transaccion

        // Vigentes en 'desde' sobre la plaza, de OTRAS personas: el propio nombramiento de la persona nunca cuenta (§12.2).
        var vigentes = await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.PlazaId == plazaId && n.PersonaId != personaId
                && n.VigenciaDesde <= desde && (n.VigenciaHasta == null || n.VigenciaHasta > desde))
            .Select(n => new { n.PersonaId, n.EsSustitucion })
            .ToListAsync(ct);

        // Ordinario de otra persona con ausencia activa: el nuevo cubre esa ausencia y solo puede ser Interino.
        foreach (var ordinario in vigentes.Where(v => !v.EsSustitucion))
        {
            if (await AusenciaEnFechaAsync(db, inst, plazaId, ordinario.PersonaId, desde, ct) is not { } ausencia) continue;
            if (condicion != Condicion.Interino) return VeredictoSustitucion.CondicionNoInterina;
            if (ausencia.Hasta is { } fin && (hasta is null || hasta > fin.AddDays(1))) return VeredictoSustitucion.ExcedeAusencia;
            return VeredictoSustitucion.Sustitucion;
        }

        // La propia persona es el propietario ausente que se re-nombra en su plaza: sigue siendo ordinario, y su ausencia
        // (ligada a persona + plaza, §12.1) sigue respaldando al sustituto vigente.
        if (await AusenciaEnFechaAsync(db, inst, plazaId, personaId, desde, ct) is not null) return VeredictoSustitucion.Ordinario;

        // Sustituto vigente sin ausencia activa que lo respalde: no entra un ordinario nuevo (§12.3).
        if (vigentes.Any(v => v.EsSustitucion)) return VeredictoSustitucion.SustitutoSinRespaldo;

        // Sin ausencia: todo como antes (un ordinario vigente de otra persona lo rechaza la exclusion de la plaza).
        return VeredictoSustitucion.Ordinario;
    }
}
