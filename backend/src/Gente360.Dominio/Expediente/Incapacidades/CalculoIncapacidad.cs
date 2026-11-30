namespace Gente360.Dominio.Expediente.Incapacidades;

public static class CalculoIncapacidad
{
    /// <summary>Dias naturales entre dos fechas, ambas inclusive; fin no puede ser anterior a inicio.</summary>
    public static int DiasNaturales(DateOnly inicio, DateOnly fin)
    {
        if (fin < inicio)
            throw new ArgumentException("La fecha de fin no puede ser anterior a la de inicio.", nameof(fin));
        return fin.DayNumber - inicio.DayNumber + 1;
    }
}
