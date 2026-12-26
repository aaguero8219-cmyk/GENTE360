using Gente360.Dominio.Carrera;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 5: motor de fechas de rige y ultimo dia de pago (puro, sin I/O).</summary>
public class CalculadoraFechasCarreraTests
{
    [Fact]
    public void RigeIngreso_es_el_primer_dia_del_mes_siguiente()
        => Assert.Equal(new DateOnly(2027, 3, 1), CalculadoraFechasCarrera.RigeIngreso(new DateOnly(2027, 2, 10)));

    [Fact]
    public void RigeIngreso_en_diciembre_pasa_a_enero_del_anio_siguiente()
        => Assert.Equal(new DateOnly(2028, 1, 1), CalculadoraFechasCarrera.RigeIngreso(new DateOnly(2027, 12, 31)));

    [Fact]
    public void RigeAjuste_en_junio_rige_1_de_julio_del_mismo_anio()
        => Assert.Equal(new DateOnly(2027, 7, 1), CalculadoraFechasCarrera.RigeAjuste(new DateOnly(2027, 6, 30)));

    [Fact]
    public void RigeAjuste_en_enero_rige_1_de_julio_del_mismo_anio()
        => Assert.Equal(new DateOnly(2027, 7, 1), CalculadoraFechasCarrera.RigeAjuste(new DateOnly(2027, 1, 1)));

    [Fact]
    public void RigeAjuste_en_julio_rige_1_de_enero_del_anio_siguiente()
        => Assert.Equal(new DateOnly(2028, 1, 1), CalculadoraFechasCarrera.RigeAjuste(new DateOnly(2027, 7, 1)));

    [Fact]
    public void RigeAjuste_en_diciembre_rige_1_de_enero_del_anio_siguiente()
        => Assert.Equal(new DateOnly(2028, 1, 1), CalculadoraFechasCarrera.RigeAjuste(new DateOnly(2027, 12, 31)));

    [Fact]
    public void UltimoDiaPago_cinco_anios_desde_julio()
        => Assert.Equal(new DateOnly(2032, 6, 30), CalculadoraFechasCarrera.UltimoDiaPago(new DateOnly(2027, 7, 1), 5));

    [Fact]
    public void UltimoDiaPago_cinco_anios_desde_enero()
        => Assert.Equal(new DateOnly(2026, 12, 31), CalculadoraFechasCarrera.UltimoDiaPago(new DateOnly(2022, 1, 1), 5));
}
