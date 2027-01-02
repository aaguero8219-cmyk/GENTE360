namespace Gente360.Dominio.Planillas.Motor;

/// <summary>Mes comercial de 30 dias: el dia 31 no cuenta y febrero llega hasta el 30.</summary>
public static class DiasComerciales
{
    public static int Contar(DateOnly desde, DateOnly hasta)
    {
        if (hasta < desde) return 0;
        var d1 = desde.Day;
        var d2 = hasta.Day;
        if (hasta.Month == 2 && hasta.Day == DateTime.DaysInMonth(hasta.Year, 2)) d2 = 30;
        else if (d2 > 30) d2 = 30;
        return (hasta.Year - desde.Year) * 360 + (hasta.Month - desde.Month) * 30 + (d2 - d1) + 1;
    }
}
