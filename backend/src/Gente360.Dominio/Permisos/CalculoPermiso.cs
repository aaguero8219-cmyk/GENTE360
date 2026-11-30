namespace Gente360.Dominio.Permisos;

public static class CalculoPermiso
{
    /// <summary>Horas decimales entre dos horas del mismo dia; fin debe ser posterior a inicio.</summary>
    public static decimal HorasEntre(TimeOnly inicio, TimeOnly fin)
    {
        if (fin <= inicio)
            throw new ArgumentException("La hora de fin debe ser posterior a la hora de inicio.", nameof(fin));
        return (decimal)(fin - inicio).TotalMinutes / 60m;
    }
}
