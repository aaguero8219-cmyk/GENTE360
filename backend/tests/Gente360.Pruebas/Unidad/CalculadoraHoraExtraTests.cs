using Gente360.Dominio.HorasExtra;

namespace Gente360.Pruebas.Unidad;

public sealed class CalculadoraHoraExtraTests
{
    [Fact]
    public void Costo_jornada_diurna_factor_1_5() =>
        Assert.Equal(12000m, CalculadoraHoraExtra.Costo(960000m, 240, 1.5m, 2m));

    [Fact]
    public void Costo_factor_doble() =>
        Assert.Equal(24000m, CalculadoraHoraExtra.Costo(960000m, 240, 2.0m, 3m));

    [Fact]
    public void ValorHora_es_salario_entre_divisor() =>
        Assert.Equal(4000m, CalculadoraHoraExtra.ValorHora(960000m, 240));

    [Fact]
    public void ValorHora_no_redondea_division_inexacta() =>
        Assert.Equal(1000m / 3m, CalculadoraHoraExtra.ValorHora(1000m, 3));

    [Fact]
    public void Costo_no_redondea_resultado_no_entero() =>
        Assert.Equal(1000m / 3m * 1.5m * 2.5m, CalculadoraHoraExtra.Costo(1000m, 3, 1.5m, 2.5m));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Costo_divisor_no_positivo_lanza(int divisor) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => CalculadoraHoraExtra.Costo(960000m, divisor, 1.5m, 2m));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ValorHora_divisor_no_positivo_lanza(int divisor) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => CalculadoraHoraExtra.ValorHora(960000m, divisor));
}
