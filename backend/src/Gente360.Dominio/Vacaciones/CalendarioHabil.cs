namespace Gente360.Dominio.Vacaciones;

/// <summary>Conteo de dias habiles (lunes a viernes, sin feriados). Funcion pura.</summary>
public static class CalendarioHabil
{
    /// <summary>Dias lun-vie en [desde, hasta] (ambos inclusive) que no son feriado. hasta &lt; desde =&gt; 0.</summary>
    public static int DiasHabiles(DateOnly desde, DateOnly hasta, IReadOnlySet<DateOnly> feriados)
    {
        var total = 0;
        for (var n = desde.DayNumber; n <= hasta.DayNumber; n++)
        {
            var f = DateOnly.FromDayNumber(n);
            if (f.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            if (feriados.Contains(f)) continue;
            total++;
        }
        return total;
    }
}
