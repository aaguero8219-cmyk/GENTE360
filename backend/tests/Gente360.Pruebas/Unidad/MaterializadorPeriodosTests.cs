using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Vacaciones;

namespace Gente360.Pruebas.Unidad;

public class MaterializadorPeriodosTests
{
    private static readonly List<TramoVacaciones> Tramos =
    [
        new() { DesdeMeses = 0, DiasHabilesPorAnio = 10 },
        new() { DesdeMeses = 60, DiasHabilesPorAnio = 12 },
        new() { DesdeMeses = 120, DiasHabilesPorAnio = 15 },
    ];
    private static readonly DateOnly Base = new(2020, 1, 1);

    [Fact]
    public void Tres_anios_tres_meses_da_tres_cerrados_y_uno_en_curso()
    {
        var ps = MaterializadorPeriodos.Materializar(Base, Tramos, new(3, 3, 0, 0, 0, 0));
        Assert.Equal(4, ps.Count);
        Assert.All(ps.Take(3), p => Assert.True(p.Cerrado));
        Assert.Equal(10m, ps[0].Devengado);
        Assert.Equal(10m, ps[1].Devengado);
        Assert.Equal(10m, ps[2].Devengado);
        Assert.False(ps[3].Cerrado);
        Assert.Null(ps[3].FechaFin);
        Assert.Equal(2.5m, ps[3].Devengado); // 10 * 3/12
        Assert.Equal(new DateOnly(2020, 1, 1), ps[0].FechaInicio);
        Assert.Equal(new DateOnly(2023, 1, 1), ps[3].FechaInicio);
        Assert.Equal(new[] { 1, 2, 3, 4 }, ps.Select(p => p.AnioOrdinal).ToArray());
        Assert.Equal(new DateOnly(2020, 12, 31), ps[0].FechaFin);
    }

    [Fact]
    public void Suma_de_periodos_igual_a_CalculadoraDevengo()
    {
        var ant = new Antiguedad(6, 0, 0, 0, 0, 0);
        var ps = MaterializadorPeriodos.Materializar(Base, Tramos, ant);
        Assert.Equal(CalculadoraDevengo.Devengado(Tramos, ant), ps.Sum(p => p.Devengado)); // 62
    }

    [Fact]
    public void Suma_con_meses_fraccionarios_igual_a_CalculadoraDevengo()
    {
        var ant = new Antiguedad(5, 6, 0, 0, 0, 0);
        var ps = MaterializadorPeriodos.Materializar(Base, Tramos, ant);
        Assert.Equal(56m, ps.Sum(p => p.Devengado)); // 5*10 + 12*6/12
        Assert.Equal(CalculadoraDevengo.Devengado(Tramos, ant), ps.Sum(p => p.Devengado));
    }

    [Fact]
    public void Sin_tramos_solo_periodo_en_curso_en_cero()
    {
        var ps = MaterializadorPeriodos.Materializar(Base, [], new(2, 5, 0, 0, 0, 0));
        Assert.Equal(0m, ps.Sum(p => p.Devengado));
        Assert.Single(ps);
        Assert.False(ps[0].Cerrado);
        Assert.Null(ps[0].FechaFin);
    }
}
