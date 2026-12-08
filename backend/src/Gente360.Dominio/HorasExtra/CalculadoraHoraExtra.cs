namespace Gente360.Dominio.HorasExtra;

/// <summary>Calculo puro del costo de la hora extra. No redondea; el redondeo es de presentacion.</summary>
public static class CalculadoraHoraExtra
{
    public static decimal ValorHora(decimal salarioBaseMensual, int divisor)
    {
        if (divisor <= 0) throw new ArgumentOutOfRangeException(nameof(divisor), "El divisor debe ser mayor que cero.");
        return salarioBaseMensual / divisor;
    }

    public static decimal Costo(decimal salarioBaseMensual, int divisor, decimal factor, decimal horas) =>
        ValorHora(salarioBaseMensual, divisor) * factor * horas;
}
