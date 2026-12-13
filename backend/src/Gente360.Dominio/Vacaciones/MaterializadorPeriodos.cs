using Gente360.Dominio.Expediente.Antiguedad;

namespace Gente360.Dominio.Vacaciones;

/// <summary>
/// Descompone el devengo en periodos: uno cerrado por cada anio completo y uno en curso con la
/// fraccion prorrateada. Funcion pura; las fechas son nominales y el devengo es la autoridad.
/// </summary>
public static class MaterializadorPeriodos
{
    public static IReadOnlyList<PeriodoCalculado> Materializar(
        DateOnly fechaBase, IReadOnlyList<TramoVacaciones> tramos, Antiguedad antiguedad)
    {
        if (tramos.Count == 0)
            return [new PeriodoCalculado(antiguedad.Anios + 1, fechaBase.AddYears(antiguedad.Anios), null, false, 0m)];
        var lista = new List<PeriodoCalculado>();
        for (var i = 1; i <= antiguedad.Anios; i++)
        {
            lista.Add(new PeriodoCalculado(
                i,
                fechaBase.AddYears(i - 1),
                fechaBase.AddYears(i).AddDays(-1),
                true,
                CalculadoraDevengo.DiasPorAnioEn(tramos, 12 * (i - 1))));
        }
        var fraccion = Math.Round(
            CalculadoraDevengo.DiasPorAnioEn(tramos, 12 * antiguedad.Anios) * antiguedad.Meses / 12m,
            2, MidpointRounding.AwayFromZero);
        lista.Add(new PeriodoCalculado(
            antiguedad.Anios + 1, fechaBase.AddYears(antiguedad.Anios), null, false, fraccion));
        return lista;
    }
}
