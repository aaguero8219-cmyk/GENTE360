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
    public void Divisor_cero_lanza() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => CalculadoraHoraExtra.Costo(960000m, 0, 1.5m, 2m));
}
