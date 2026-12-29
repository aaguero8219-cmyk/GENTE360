using Gente360.Dominio.Planillas.Configuracion;

namespace Gente360.Dominio.Planillas.Insumos;

public sealed record Tramo(DateOnly Desde, DateOnly Hasta);

/// <summary>Divide un anio en periodos continuos segun la frecuencia de pago. No conoce la BD ni el calendario de feriados.</summary>
public static class GeneradorPeriodos
{
    /// <summary>
    /// Tramos que INICIAN en el anio, desde <paramref name="inicio"/>. Mensual exige iniciar el dia 1; quincenal, el 1 o el 16.
    /// En semanal y bisemanal el ultimo tramo puede terminar en el anio siguiente. Null si el inicio no calza con la frecuencia.
    /// </summary>
    public static IReadOnlyList<Tramo>? Generar(int anio, FrecuenciaPago frecuencia, DateOnly inicio)
    {
        if (inicio.Year != anio) return null;
        if (frecuencia == FrecuenciaPago.Mensual && inicio.Day != 1) return null;
        if (frecuencia == FrecuenciaPago.Quincenal && inicio.Day is not (1 or 16)) return null;
        var lista = new List<Tramo>();
        for (var d = inicio; d.Year == anio;)
        {
            var hasta = frecuencia switch
            {
                FrecuenciaPago.Mensual => FinDeMes(d),
                FrecuenciaPago.Quincenal => d.Day == 1 ? d.AddDays(14) : FinDeMes(d),
                FrecuenciaPago.Bisemanal => d.AddDays(13),
                _ => d.AddDays(6),
            };
            lista.Add(new Tramo(d, hasta));
            d = hasta.AddDays(1);
        }
        return lista;
    }

    /// <summary>Fecha del adelanto de un mes: el 15 o, si cae en fin de semana, el viernes anterior.</summary>
    public static DateOnly Adelanto(DateOnly mes) => DiaHabilAnterior(new DateOnly(mes.Year, mes.Month, 15));

    /// <summary>Si cae sabado o domingo, el viernes anterior.</summary>
    public static DateOnly DiaHabilAnterior(DateOnly d) => d.DayOfWeek switch
    {
        DayOfWeek.Saturday => d.AddDays(-1),
        DayOfWeek.Sunday => d.AddDays(-2),
        _ => d,
    };

    private static DateOnly FinDeMes(DateOnly d) => new(d.Year, d.Month, DateTime.DaysInMonth(d.Year, d.Month));
}
