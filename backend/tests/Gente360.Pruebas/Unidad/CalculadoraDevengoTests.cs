using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Vacaciones;

namespace Gente360.Pruebas.Unidad;

public class CalculadoraDevengoTests
{
    private static readonly List<TramoVacaciones> Tramos =
    [
        new() { DesdeMeses = 0, DiasHabilesPorAnio = 10 },
        new() { DesdeMeses = 60, DiasHabilesPorAnio = 12 },
        new() { DesdeMeses = 120, DiasHabilesPorAnio = 15 },
    ];

    private static Antiguedad Ant(int anios, int meses) => new(anios, meses, 0, 0, 0, 0);

    [Fact]
    public void Sin_tramos_es_cero() =>
        Assert.Equal(0m, CalculadoraDevengo.Devengado([], Ant(3, 2)));

    [Fact]
    public void Primer_anio_usa_primer_tramo() =>
        Assert.Equal(10m, CalculadoraDevengo.Devengado(Tramos, Ant(1, 0)));

    [Fact]
    public void Cambio_de_tramo_en_sexto_anio() =>
        Assert.Equal(62m, CalculadoraDevengo.Devengado(Tramos, Ant(6, 0)));

    [Fact]
    public void Prorratea_meses_en_curso() =>
        Assert.Equal(56m, CalculadoraDevengo.Devengado(Tramos, Ant(5, 6)));

    [Fact]
    public void DiasPorAnioEn_toma_el_mayor_desde_bajo_el_umbral()
    {
        Assert.Equal(10m, CalculadoraDevengo.DiasPorAnioEn(Tramos, 0));
        Assert.Equal(10m, CalculadoraDevengo.DiasPorAnioEn(Tramos, 59));
        Assert.Equal(12m, CalculadoraDevengo.DiasPorAnioEn(Tramos, 60));
        Assert.Equal(15m, CalculadoraDevengo.DiasPorAnioEn(Tramos, 500));
        Assert.Equal(0m, CalculadoraDevengo.DiasPorAnioEn([new() { DesdeMeses = 12, DiasHabilesPorAnio = 5 }], 6));
    }
}
