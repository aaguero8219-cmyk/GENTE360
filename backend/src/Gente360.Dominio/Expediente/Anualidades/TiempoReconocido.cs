namespace Gente360.Dominio.Expediente.Anualidades;

/// <summary>
/// Tiempo de otras instituciones que suma antiguedad para elegir el tramo de vacaciones (Inc 40). No crea periodos ni dias de
/// anios anteriores: solo cambia cuantos dias da cada anio de servicio que termine despues de que rige el reconocimiento.
/// </summary>
public static class TiempoReconocido
{
    /// <summary>
    /// Meses que se suman a un anio de servicio que termina en la fecha dada. Si la fecha base de antiguedad ya se adelanto por
    /// ese mismo tiempo (es anterior al ingreso), esos meses se descuentan para no contarlos dos veces.
    /// </summary>
    public static Func<DateOnly, int> Meses(DateOnly fechaBase, DateOnly ingreso, IEnumerable<ReconocimientoAnualidad> reconocimientos)
    {
        var aprobados = reconocimientos.Where(r => r is { Origen: OrigenAnualidad.OtraInstitucion, Estado: EstadoAnualidad.Aprobado }).ToList();
        var yaIncluidos = 0;
        while (fechaBase.AddMonths(yaIncluidos + 1) <= ingreso) yaIncluidos++;
        return fin => Math.Max(0, aprobados.Where(r => r.Rige <= fin).Sum(r => r.Cantidad) * 12 - yaIncluidos);
    }
}
