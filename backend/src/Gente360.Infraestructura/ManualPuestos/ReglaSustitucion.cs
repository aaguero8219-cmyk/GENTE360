using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.ManualPuestos;

public enum VeredictoSustitucion { Ordinario, Sustitucion, CondicionNoInterina, SustitutoSinRespaldo }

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
    /// Ausencia activa en <paramref name="fecha"/> de <paramref name="personaId"/> sobre la plaza (desde &lt;= F &lt;= hasta,
    /// hasta nulo = abierta). La condición "la persona tiene ordinario vigente" la verifica el llamador cuando aplica.
    /// </summary>
    internal static Task<bool> AusenciaEnFechaAsync(Gente360DbContext db, long inst, long plazaId, long personaId, DateOnly fecha, CancellationToken ct) =>
        db.AusenciasTitularPlaza.AsNoTracking().AnyAsync(a => a.InstitucionId == inst && a.PlazaId == plazaId && a.PersonaId == personaId
            && a.Desde <= fecha && (a.Hasta == null || fecha <= a.Hasta), ct);

    internal static async Task<VeredictoSustitucion> EvaluarAsync(Gente360DbContext db, long inst, long plazaId, long personaId,
        DateOnly desde, Condicion condicion, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("ReglaSustitucion.EvaluarAsync requiere una transacci\u00f3n abierta.");
        await BloquearPlazaAsync(db, inst, plazaId, ct);

        // Vigentes en 'desde' sobre la plaza, de OTRAS personas: el propio nombramiento de la persona nunca cuenta (§12.2).
        var vigentes = await db.Nombramientos.AsNoTracking()
            .Where(n => n.InstitucionId == inst && n.PlazaId == plazaId && n.PersonaId != personaId
                && n.VigenciaDesde <= desde && (n.VigenciaHasta == null || n.VigenciaHasta > desde))
            .Select(n => new { n.PersonaId, n.EsSustitucion })
            .ToListAsync(ct);

        // Ordinario de otra persona con ausencia activa: el nuevo cubre esa ausencia y solo puede ser Interino.
        foreach (var ordinario in vigentes.Where(v => !v.EsSustitucion))
            if (await AusenciaEnFechaAsync(db, inst, plazaId, ordinario.PersonaId, desde, ct))
                return condicion == Condicion.Interino ? VeredictoSustitucion.Sustitucion : VeredictoSustitucion.CondicionNoInterina;

        // La propia persona es el propietario ausente que se re-nombra en su plaza: sigue siendo ordinario, y su ausencia
        // (ligada a persona + plaza, §12.1) sigue respaldando al sustituto vigente.
        if (await AusenciaEnFechaAsync(db, inst, plazaId, personaId, desde, ct)) return VeredictoSustitucion.Ordinario;

        // Sustituto vigente sin ausencia activa que lo respalde: no entra un ordinario nuevo (§12.3).
        if (vigentes.Any(v => v.EsSustitucion)) return VeredictoSustitucion.SustitutoSinRespaldo;

        // Sin ausencia: todo como antes (un ordinario vigente de otra persona lo rechaza la exclusion de la plaza).
        return VeredictoSustitucion.Ordinario;
    }
}
