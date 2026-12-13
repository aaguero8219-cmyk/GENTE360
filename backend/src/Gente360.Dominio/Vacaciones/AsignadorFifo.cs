namespace Gente360.Dominio.Vacaciones;

/// <summary>Saldo disponible de un periodo para la asignacion FIFO.</summary>
public sealed record SaldoPeriodoFifo(long PeriodoId, decimal Disponible, bool EsEnCurso);

/// <summary>Trozo de un dia (o dia completo) cargado a un periodo.</summary>
public sealed record AsignacionDia(DateOnly Fecha, long PeriodoId, decimal Fraccion);

/// <summary>Faltante &gt; 0 solo si permitirNegativo=false y el saldo positivo no alcanzo.</summary>
public sealed record ResultadoFifo(IReadOnlyList<AsignacionDia> Asignaciones, decimal Faltante);

/// <summary>
/// Asigna dias de vacaciones a periodos en orden FIFO (viejo a nuevo, el en curso al final).
/// Funcion pura. Contrato del caller: cada Fraccion debe ser &gt; 0 y los dias venir en orden de fecha;
/// con permitirNegativo=true debe existir al menos un periodo con EsEnCurso (si no, ArgumentException).
/// </summary>
public static class AsignadorFifo
{
    public static ResultadoFifo Asignar(
        IReadOnlyList<SaldoPeriodoFifo> periodos,
        IReadOnlyList<(DateOnly Fecha, decimal Fraccion)> dias,
        bool permitirNegativo)
    {
        if (permitirNegativo && !periodos.Any(p => p.EsEnCurso))
            throw new ArgumentException("permitirNegativo exige un periodo en curso (EsEnCurso = true).", nameof(periodos));

        var restantes = periodos.Select(p => p.Disponible).ToArray();
        var enCurso = -1;
        for (var i = periodos.Count - 1; i >= 0; i--)
            if (periodos[i].EsEnCurso) { enCurso = i; break; }

        var asignaciones = new List<AsignacionDia>();
        var faltante = 0m;

        foreach (var (fecha, fraccion) in dias)
        {
            var porAsignar = fraccion;
            for (var i = 0; i < periodos.Count && porAsignar > 0m; i++)
            {
                if (restantes[i] <= 0m) continue;
                var toma = Math.Min(porAsignar, restantes[i]);
                asignaciones.Add(new AsignacionDia(fecha, periodos[i].PeriodoId, toma));
                restantes[i] -= toma;
                porAsignar -= toma;
            }

            if (porAsignar <= 0m) continue;

            if (permitirNegativo && enCurso >= 0)
            {
                asignaciones.Add(new AsignacionDia(fecha, periodos[enCurso].PeriodoId, porAsignar));
                restantes[enCurso] -= porAsignar;
            }
            else
            {
                faltante += porAsignar;
            }
        }

        return new ResultadoFifo(asignaciones, faltante);
    }
}
