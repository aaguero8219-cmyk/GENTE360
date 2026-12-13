using Gente360.Dominio.Vacaciones;
using Xunit;

namespace Gente360.Pruebas.Unidad;

public class AsignadorFifoTests
{
    private static readonly DateOnly D1 = new(2026, 5, 10), D2 = new(2026, 5, 11);

    [Fact]
    public void Un_dia_entero_cabe_en_el_primer_periodo()
    {
        var r = AsignadorFifo.Asignar([new(1, 3m, false), new(2, 5m, true)], [(D1, 1.0m)], false);
        Assert.Equal(0m, r.Faltante);
        Assert.Equal([new AsignacionDia(D1, 1, 1.0m)], r.Asignaciones);
    }

    [Fact]
    public void Dia_se_parte_cuando_el_periodo_no_alcanza()
    {
        var r = AsignadorFifo.Asignar([new(1, 0.5m, false), new(2, 5m, true)], [(D1, 1.0m)], false);
        Assert.Equal([new AsignacionDia(D1, 1, 0.5m), new AsignacionDia(D1, 2, 0.5m)], r.Asignaciones);
    }

    [Fact]
    public void Vacia_saldo_fraccionario_no_multiplo_de_medio()
    {
        var r = AsignadorFifo.Asignar([new(1, 0.33m, false), new(2, 5m, true)], [(D1, 1.0m)], false);
        Assert.Equal([new AsignacionDia(D1, 1, 0.33m), new AsignacionDia(D1, 2, 0.67m)], r.Asignaciones);
    }

    [Fact]
    public void Salta_periodo_en_negativo()
    {
        var r = AsignadorFifo.Asignar([new(1, -2m, false), new(2, 3m, true)], [(D1, 1.0m)], false);
        Assert.Equal([new AsignacionDia(D1, 2, 1.0m)], r.Asignaciones);
    }

    [Fact]
    public void Sin_saldo_y_sin_negativo_reporta_faltante()
    {
        var r = AsignadorFifo.Asignar([new(1, 1m, true)], [(D1, 1.0m), (D2, 1.0m)], false);
        Assert.Equal(1.0m, r.Faltante);
        Assert.Equal([new AsignacionDia(D1, 1, 1.0m)], r.Asignaciones);
    }

    [Fact]
    public void Con_negativo_el_faltante_cae_en_el_periodo_en_curso()
    {
        var r = AsignadorFifo.Asignar([new(1, 1m, false), new(2, 0m, true)], [(D1, 1.0m), (D2, 1.0m)], true);
        Assert.Equal(0m, r.Faltante);
        Assert.Equal([new AsignacionDia(D1, 1, 1.0m), new AsignacionDia(D2, 2, 1.0m)], r.Asignaciones);
    }

    [Fact]
    public void Con_negativo_sin_periodo_en_curso_lanza()
    {
        Assert.Throws<ArgumentException>(() => AsignadorFifo.Asignar([new(1, 0m, false)], [(D1, 1.0m)], true));
    }
}
