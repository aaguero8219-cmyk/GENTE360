namespace Gente360.Dominio.Carrera;

/// <summary>Inc 27: motor puro de fechas de rige y ultimo dia de pago de Carrera Profesional (sin I/O).</summary>
public static class CalculadoraFechasCarrera
{
    /// <summary>Ingreso: rige el primer dia del mes siguiente al recibo.</summary>
    public static DateOnly RigeIngreso(DateOnly recibo)
        => new DateOnly(recibo.Year, recibo.Month, 1).AddMonths(1);

    /// <summary>Ajuste: recibo ene-jun rige el 1 de julio del mismo año; jul-dic rige el 1 de enero del siguiente.</summary>
    public static DateOnly RigeAjuste(DateOnly recibo)
        => recibo.Month <= 6 ? new DateOnly(recibo.Year, 7, 1) : new DateOnly(recibo.Year + 1, 1, 1);

    /// <summary>Ultimo dia de pago: rige + años de vigencia - 1 dia.</summary>
    public static DateOnly UltimoDiaPago(DateOnly rige, int aniosVigencia)
        => rige.AddYears(aniosVigencia).AddDays(-1);

    /// <summary>Dias habiles que tiene la persona para recurrir una denegacion (spec 10; calendario habil de la institucion).</summary>
    public const int DiasHabilesRecurso = 3;

    /// <summary>
    /// Ultimo dia del plazo: el <paramref name="diasHabiles"/>-esimo dia habil (lunes a viernes que no sea feriado) contado a partir del dia
    /// SIGUIENTE a <paramref name="desde"/> (el dia de la resolucion no cuenta).
    /// </summary>
    public static DateOnly PlazoRecurso(DateOnly desde, int diasHabiles, IReadOnlySet<DateOnly> feriados)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(diasHabiles, 1);
        var fecha = desde;
        var contados = 0;
        while (contados < diasHabiles)
        {
            fecha = fecha.AddDays(1);
            if (fecha.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || feriados.Contains(fecha)) continue;
            contados++;
        }
        return fecha;
    }
}
