namespace Gente360.Dominio.Carrera;

/// <summary>Inc 27: motor puro de fechas de rige y ultimo dia de pago de Carrera Profesional (sin I/O).</summary>
public static class CalculadoraFechasCarrera
{
    /// <summary>Ingreso: rige el primer dia del mes siguiente al recibo.</summary>
    public static DateOnly RigeIngreso(DateOnly recibo)
        => new DateOnly(recibo.Year, recibo.Month, 1).AddMonths(1);

    /// <summary>Ajuste: recibo ene-jun rige el 1 de julio del mismo año; jul-dic rige el 1 de enero del siguiente.</summary>
    public static DateOnly RigeAjuste(DateOnly recibo)
        => recibo.Month <= 6 ? new DateOnly(recibo.Year, 7, 1) : new DateOnly(recibo.Year + 1, 1, 1);

    /// <summary>Ultimo dia de pago: rige + años de vigencia - 1 dia.</summary>
    public static DateOnly UltimoDiaPago(DateOnly rige, int aniosVigencia)
        => rige.AddYears(aniosVigencia).AddDays(-1);
}
