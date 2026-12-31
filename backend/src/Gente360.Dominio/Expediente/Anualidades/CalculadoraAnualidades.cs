using Gente360.Dominio.Expediente.Antiguedad;

namespace Gente360.Dominio.Expediente.Anualidades;

/// <summary>Situacion de un anio de servicio en la institucion.</summary>
public enum SituacionAnio { EnCurso, SinReconocer, PorAprobar, Reconocida }

/// <summary>Anio de servicio en la institucion. Hasta = ultimo dia que lo completa (si esta en curso, el previsto; nulo si una licencia abierta lo tiene detenido).</summary>
public sealed record AnioServicio(int Numero, DateOnly Desde, DateOnly? Hasta, SituacionAnio Situacion, long? ReconocimientoId,
    string? Resolucion, DateOnly? Rige);

/// <summary>
/// Anios de servicio en la institucion y su situacion. Funcion pura. Los dias no computables (licencia sin goce) retrasan
/// el cumplimiento de cada anio. Cumplir el anio no lo reconoce: eso lo decide un reconocimiento aprobado.
/// </summary>
public static class CalculadoraAnualidades
{
    public static IReadOnlyList<AnioServicio> Anios(DateOnly ingreso, DateOnly corte, IReadOnlyList<PeriodoNoComputable> periodos,
        IEnumerable<ReconocimientoAnualidad> reconocimientos)
    {
        if (corte < ingreso) return [];
        var propios = reconocimientos.Where(r => r.Origen == OrigenAnualidad.Institucion && r.Activo).ToList();
        var lista = new List<AnioServicio>();
        var desde = ingreso;
        for (var n = 1; ; n++)
        {
            var siguiente = Cumplimiento(ingreso, n, periodos);
            var cumplido = siguiente is { } s && s <= corte;
            var r = propios.FirstOrDefault(x => x.PrimerAnio <= n && n <= x.UltimoAnio);
            var situacion = !cumplido ? SituacionAnio.EnCurso
                : r is null ? SituacionAnio.SinReconocer
                : r.Estado == EstadoAnualidad.Aprobado ? SituacionAnio.Reconocida : SituacionAnio.PorAprobar;
            lista.Add(new AnioServicio(n, desde, siguiente?.AddDays(-1), situacion, cumplido ? r?.Id : null,
                cumplido ? r?.Resolucion : null, cumplido ? r?.Rige : null));
            if (!cumplido) return lista;
            desde = siguiente!.Value;
        }
    }

    public static int Cumplidos(DateOnly ingreso, DateOnly corte, IReadOnlyList<PeriodoNoComputable> periodos) =>
        CalculadoraAntiguedad.Calcular(ingreso, corte, periodos).Anios;

    /// <summary>Anios que puede sustentar un tramo de otra institucion: los completos, mas uno si queda fraccion.</summary>
    public static int MaximoTramo(DateOnly desde, DateOnly hasta)
    {
        var fin = hasta.AddDays(1);
        var a = CalculadoraAntiguedad.Calcular(desde, fin, []);
        return a.Anios + (a.Meses > 0 || a.Semanas > 0 || a.Dias > 0 ? 1 : 0);
    }

    /// <summary>
    /// Primera fecha en que se completan n anios. Nulo si un periodo no computable abierto impide completarlos.
    /// </summary>
    private static DateOnly? Cumplimiento(DateOnly ingreso, int n, IReadOnlyList<PeriodoNoComputable> periodos)
    {
        var limite = ingreso.AddYears(n + 100);
        var fecha = ingreso.AddYears(n);
        while (fecha < limite)
        {
            var perdidos = CalculadoraAntiguedad.Calcular(ingreso, fecha, periodos).DiasNoComputables;
            var nueva = ingreso.AddDays(perdidos).AddYears(n);
            if (nueva <= fecha) return fecha;
            fecha = nueva;
        }
        return null;
    }
}
