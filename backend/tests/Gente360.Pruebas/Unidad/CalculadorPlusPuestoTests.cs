using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Pluses;
using Xunit;

namespace Gente360.Pruebas.Unidad;

public class CalculadorPlusPuestoTests
{
    private static ValorColumna V(TipoDatoColumna t, ModoValor? m, decimal? n) => new(t, m, n);
    private static ResultadoPlusPuesto R(EstadoPlusPuesto e, decimal? f = null, decimal? u = null) => new(e, f, u);

    [Fact]
    public void porcentaje_sobre_la_base()
    {
        var r = CalculadorPlusPuesto.Calcular(TipoPlus.Anios,
            [V(TipoDatoColumna.MontoOPorcentaje, ModoValor.Porcentaje, 65m)], 1_250_000m, EsquemaSalarial.Compuesto);
        Assert.Equal(R(EstadoPlusPuesto.Calculado, 812_500.00m), r);
    }

    [Fact]
    public void porcentaje_sin_base_es_SinEscala()
    {
        var r = CalculadorPlusPuesto.Calcular(TipoPlus.Anios,
            [V(TipoDatoColumna.MontoOPorcentaje, ModoValor.Porcentaje, 65m)], null, EsquemaSalarial.Compuesto);
        Assert.Equal(R(EstadoPlusPuesto.SinEscala), r);
    }

    [Fact]
    public void sin_base_no_hay_monto_parcial()
    {
        var r = CalculadorPlusPuesto.Calcular(TipoPlus.Anios,
            [V(TipoDatoColumna.Monetario, null, 50_000m), V(TipoDatoColumna.MontoOPorcentaje, ModoValor.Porcentaje, 10m)],
            null, EsquemaSalarial.Compuesto);
        Assert.Equal(R(EstadoPlusPuesto.SinEscala), r);
    }

    [Fact]
    public void solo_por_unidad_es_SegunPersona()
    {
        IReadOnlyList<ValorColumna> v = [V(TipoDatoColumna.CantidadDeMontoOPorcentaje, ModoValor.Monto, 18_000m)];
        Assert.Equal(R(EstadoPlusPuesto.SegunPersona, null, 18_000m),
            CalculadorPlusPuesto.Calcular(TipoPlus.Cantidad, v, null, EsquemaSalarial.Compuesto));
        Assert.Equal(126_000m,
            CalculadorPlusPuesto.Calcular(TipoPlus.Cantidad, v, null, EsquemaSalarial.Compuesto, 7m));
    }

    [Fact]
    public void mixto_es_Calculado_con_los_dos_montos()
    {
        IReadOnlyList<ValorColumna> v =
        [
            V(TipoDatoColumna.Monetario, null, 25_000m),
            V(TipoDatoColumna.CantidadDeMontoOPorcentaje, ModoValor.Porcentaje, 1.5m),
        ];
        Assert.Equal(R(EstadoPlusPuesto.Calculado, 25_000m, 15_000m),
            CalculadorPlusPuesto.Calcular(TipoPlus.Cantidad, v, 1_000_000m, EsquemaSalarial.Compuesto));
        Assert.Equal(70_000m,
            CalculadorPlusPuesto.Calcular(TipoPlus.Cantidad, v, 1_000_000m, EsquemaSalarial.Compuesto, 3m));
    }

    [Fact]
    public void cada_aporte_se_redondea_antes_de_sumar()
    {
        var r = CalculadorPlusPuesto.Calcular(TipoPlus.Anios,
            [V(TipoDatoColumna.MontoOPorcentaje, ModoValor.Porcentaje, 0.125m),
             V(TipoDatoColumna.MontoOPorcentaje, ModoValor.Porcentaje, 0.125m)], 100m, EsquemaSalarial.Compuesto);
        Assert.Equal(0.26m, r.MontoFijo);
    }

    [Fact]
    public void numerico_y_texto_no_aportan()
    {
        var r = CalculadorPlusPuesto.Calcular(TipoPlus.Anios,
            [V(TipoDatoColumna.Monetario, null, 10_000m), V(TipoDatoColumna.Numerico, null, 99m),
             V(TipoDatoColumna.Texto, null, null)], null, EsquemaSalarial.Compuesto);
        Assert.Equal(R(EstadoPlusPuesto.Calculado, 10_000m), r);
    }

    [Fact]
    public void solo_informativas_es_SoloInformativo()
    {
        var r = CalculadorPlusPuesto.Calcular(TipoPlus.Anios,
            [V(TipoDatoColumna.Numerico, null, 99m), V(TipoDatoColumna.Texto, null, null)], 1_000m, EsquemaSalarial.Compuesto);
        Assert.Equal(R(EstadoPlusPuesto.SoloInformativo), r);
    }

    [Fact]
    public void sin_valores()
    {
        Assert.Equal(R(EstadoPlusPuesto.SinValores),
            CalculadorPlusPuesto.Calcular(TipoPlus.Anios, [], 1_000m, EsquemaSalarial.Compuesto));
    }

    [Fact]
    public void puntos_es_SegunCarrera()
    {
        var r = CalculadorPlusPuesto.Calcular(TipoPlus.Puntos,
            [V(TipoDatoColumna.Monetario, null, 5m)], 1_000m, EsquemaSalarial.Compuesto);
        Assert.Equal(R(EstadoPlusPuesto.SegunCarrera), r);
    }

    [Fact]
    public void global_es_NoAplicaSalarioGlobal()
    {
        IReadOnlyList<ValorColumna> v = [V(TipoDatoColumna.Monetario, null, 5m)];
        Assert.Equal(R(EstadoPlusPuesto.NoAplicaSalarioGlobal),
            CalculadorPlusPuesto.Calcular(TipoPlus.Anios, v, 1_000m, EsquemaSalarial.Global));
        Assert.Equal(R(EstadoPlusPuesto.NoAplicaSalarioGlobal),
            CalculadorPlusPuesto.Calcular(TipoPlus.Puntos, v, 1_000m, EsquemaSalarial.Global));
    }

    [Fact]
    public void monto_para_la_persona_es_null_si_no_se_puede_calcular()
    {
        IReadOnlyList<ValorColumna> monet = [V(TipoDatoColumna.Monetario, null, 5m)];
        IReadOnlyList<ValorColumna> pct = [V(TipoDatoColumna.MontoOPorcentaje, ModoValor.Porcentaje, 5m)];
        IReadOnlyList<ValorColumna> info = [V(TipoDatoColumna.Numerico, null, 5m)];
        Assert.Null(CalculadorPlusPuesto.Calcular(TipoPlus.Anios, pct, null, EsquemaSalarial.Compuesto, 1m));
        Assert.Null(CalculadorPlusPuesto.Calcular(TipoPlus.Anios, [], 1m, EsquemaSalarial.Compuesto, 1m));
        Assert.Null(CalculadorPlusPuesto.Calcular(TipoPlus.Puntos, monet, 1m, EsquemaSalarial.Compuesto, 1m));
        Assert.Null(CalculadorPlusPuesto.Calcular(TipoPlus.Anios, monet, 1m, EsquemaSalarial.Global, 1m));
        Assert.Null(CalculadorPlusPuesto.Calcular(TipoPlus.Anios, info, 1m, EsquemaSalarial.Compuesto, 1m));
    }
}
