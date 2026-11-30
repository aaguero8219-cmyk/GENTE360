using Gente360.Dominio.Expediente.Antiguedad;

namespace Gente360.Dominio.Vacaciones;

/// <summary>Devengo de vacaciones segun los tramos de un programa. Funcion pura.</summary>
public static class CalculadoraDevengo
{
    /// <summary>Dias por anio del tramo aplicable (mayor DesdeMeses &lt;= meses); 0 si ninguno.</summary>
    public static decimal DiasPorAnioEn(IReadOnlyList<TramoVacaciones> tramos, int meses)
    {
        TramoVacaciones? mejor = null;
        foreach (var t in tramos)
            if (t.DesdeMeses <= meses && (mejor is null || t.DesdeMeses > mejor.DesdeMeses))
                mejor = t;
        return mejor?.DiasHabilesPorAnio ?? 0m;
    }

    /// <summary>
    /// Suma, por cada anio completo, los dias del tramo vigente al inicio de ese anio, mas la
    /// fraccion prorrateada de los meses del anio en curso (tramo del anio en curso).
    /// </summary>
    public static decimal Devengado(IReadOnlyList<TramoVacaciones> tramos, Antiguedad antiguedad)
    {
        if (tramos.Count == 0) return 0m;
        var suma = 0m;
        for (var i = 1; i <= antiguedad.Anios; i++)
            suma += DiasPorAnioEn(tramos, 12 * (i - 1));
        var fraccion = Math.Round(
            DiasPorAnioEn(tramos, 12 * antiguedad.Anios) * antiguedad.Meses / 12m,
            2, MidpointRounding.AwayFromZero);
        return suma + fraccion;
    }
}
