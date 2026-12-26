using Gente360.Dominio.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Carrera;

public sealed record ResultadoElegibilidadEvaluacion(bool Permite, string Motivo);

/// <summary>Consultas de apoyo al estudio (Inc 27): elegibilidad por evaluacion y salario de referencia vigente. Siempre filtradas por institucion.</summary>
public static class ConsultaEvaluacionSalario
{
    /// <summary>El ajuste del ano <paramref name="anioAjuste"/> exige evaluacion de <paramref name="anioAjuste"/>-1 de Muy Bueno o superior (o excepcion justificada).</summary>
    public static async Task<ResultadoElegibilidadEvaluacion> PermiteAjusteAsync(Gente360DbContext db, long inst, long personaId, int anioAjuste, CancellationToken ct = default)
    {
        var ev = await db.EvaluacionesAnuales.AsNoTracking()
            .FirstOrDefaultAsync(e => e.InstitucionId == inst && e.PersonaId == personaId && e.Anio == anioAjuste - 1, ct);
        if (ev is null) return new(false, $"No hay evaluaci\u00f3n anual {anioAjuste - 1}: no se puede verificar el requisito de Muy Bueno.");
        return ev.HabilitaAjusteAnioSiguiente()
            ? new(true, "Cumple la evaluaci\u00f3n del a\u00f1o anterior.")
            : new(false, $"La evaluaci\u00f3n {ev.Anio} es inferior a Muy Bueno: impide el ajuste del {anioAjuste}.");
    }

    public static Task<SalarioReferencia?> VigenteAsync(Gente360DbContext db, long inst, long personaId, CancellationToken ct = default) =>
        db.SalariosReferencia.AsNoTracking().Where(s => s.InstitucionId == inst && s.PersonaId == personaId)
            .OrderByDescending(s => s.FechaCorte).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
}
