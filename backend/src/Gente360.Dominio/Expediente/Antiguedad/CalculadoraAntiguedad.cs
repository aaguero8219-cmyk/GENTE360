namespace Gente360.Dominio.Expediente.Antiguedad;

/// <summary>
/// Calculo puro de antiguedad en dias naturales (decision 11-C). Los dias de periodos no computables
/// (licencia sin goce) que caen dentro de [fechaBase, fechaCorte) desplazan la fecha base efectiva.
/// Descomposicion: meses completos de calendario desde la fecha base efectiva (anios = meses/12); el resto en
/// dias se expresa en semanas y dias. Si el dia de la fecha base no existe en el mes destino (p. ej. 31 o 29-feb)
/// se usa el ultimo dia de ese mes, de modo que 31-ene a 28-feb ya es un mes completo.
/// </summary>
public static class CalculadoraAntiguedad
{
    public static Antiguedad Calcular(DateOnly fechaBase, DateOnly fechaCorte, IEnumerable<PeriodoNoComputable> periodos)
    {
        if (fechaCorte <= fechaBase) return new Antiguedad(0, 0, 0, 0, 0, 0);

        var noComputables = DiasNoComputables(fechaBase, fechaCorte, periodos);
        var baseEfectiva = fechaBase.AddDays(noComputables);
        if (fechaCorte <= baseEfectiva) return new Antiguedad(0, 0, 0, 0, 0, noComputables);

        // Mayor numero de meses m con baseEfectiva.AddMonths(m) <= fechaCorte (siempre desde la base, sin acumular recortes).
        var meses = (fechaCorte.Year - baseEfectiva.Year) * 12 + (fechaCorte.Month - baseEfectiva.Month);
        if (baseEfectiva.AddMonths(meses) > fechaCorte) meses--;
        var resto = fechaCorte.DayNumber - baseEfectiva.AddMonths(meses).DayNumber;

        return new Antiguedad(meses / 12, meses % 12, resto / 7, resto % 7,
            fechaCorte.DayNumber - baseEfectiva.DayNumber, noComputables);
    }

    /// <summary>Dias distintos de [fechaBase, fechaCorte) cubiertos por algun periodo (los traslapes no se cuentan dos veces).</summary>
    private static int DiasNoComputables(DateOnly fechaBase, DateOnly fechaCorte, IEnumerable<PeriodoNoComputable> periodos)
    {
        var ultimo = fechaCorte.AddDays(-1); // el dia de corte aun no ha transcurrido
        var tramos = new List<(int Ini, int Fin)>();
        foreach (var p in periodos)
        {
            var ini = p.Desde > fechaBase ? p.Desde : fechaBase;
            var fin = p.Hasta is { } h && h < ultimo ? h : ultimo;
            if (fin >= ini) tramos.Add((ini.DayNumber, fin.DayNumber));
        }
        tramos.Sort();
        var total = 0;
        var cubiertoHasta = int.MinValue;
        foreach (var (ini, fin) in tramos)
        {
            var desde = Math.Max(ini, cubiertoHasta == int.MinValue ? ini : cubiertoHasta + 1);
            if (fin >= desde) total += fin - desde + 1;
            cubiertoHasta = Math.Max(cubiertoHasta, fin);
        }
        return total;
    }
}
