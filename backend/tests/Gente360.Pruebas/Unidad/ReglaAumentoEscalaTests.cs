using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;

namespace Gente360.Pruebas.Unidad;

public sealed class ReglaAumentoEscalaTests
{
    private static EntradaAumento Compuesto(decimal pluses, decimal? plusesProy = null, bool aplicaGlobal = true,
        decimal anterior = 800000m, decimal baseNueva = 840000m) =>
        new(EsquemaSalarial.Compuesto, anterior, baseNueva, 1050000m, aplicaGlobal, pluses, plusesProy ?? pluses);

    [Fact]
    public void caso_10_compuesto_con_pluses_100000_aumenta()
    {
        var d = ReglaAumentoEscala.Decidir(Compuesto(100000m));
        Assert.Equal(new DecisionAumento(ResultadoAumento.Aumento, ClaseMovimiento.AumentoEscala, EsquemaSalarial.Compuesto,
            840000m, 900000m, 940000m, 1050000m), d);
    }

    [Fact]
    public void caso_10_compuesto_con_pluses_220000_se_traslada()
    {
        var d = ReglaAumentoEscala.Decidir(Compuesto(220000m));
        Assert.Equal(new DecisionAumento(ResultadoAumento.AumentoConTraslado, ClaseMovimiento.AumentoEscala, EsquemaSalarial.Global,
            1050000m, 1020000m, 1060000m, 1050000m), d);
    }

    [Fact]
    public void caso_10_compuesto_con_pluses_300000_se_congela()
    {
        var d = ReglaAumentoEscala.Decidir(Compuesto(300000m));
        Assert.Equal(new DecisionAumento(ResultadoAumento.Congelado, ClaseMovimiento.ActualizacionInformacion, EsquemaSalarial.Compuesto,
            800000m, 1100000m, 1140000m, 1050000m), d);
    }

    [Fact]
    public void caso_10_global_aumenta()
    {
        var d = ReglaAumentoEscala.Decidir(new(EsquemaSalarial.Global, 1000000m, null, 1050000m, true, null, null));
        Assert.Equal(new DecisionAumento(ResultadoAumento.Aumento, ClaseMovimiento.AumentoEscala, EsquemaSalarial.Global,
            1050000m, null, null, null), d);
    }

    [Fact]
    public void compuesto_igual_al_global_se_traslada() =>
        Assert.Equal(ResultadoAumento.AumentoConTraslado, ReglaAumentoEscala.Decidir(Compuesto(250000m)).Resultado);

    [Fact]
    public void proyectado_justo_bajo_el_global_aumenta() =>
        Assert.Equal(ResultadoAumento.Aumento, ReglaAumentoEscala.Decidir(Compuesto(209999.99m)).Resultado);

    [Fact]
    public void porcentual_recalculado_cambia_el_proyectado()
    {
        var d = ReglaAumentoEscala.Decidir(Compuesto(200000m, 210000m));
        Assert.Equal(1050000m, d.CompuestoProyectado);
        Assert.Equal(ResultadoAumento.AumentoConTraslado, d.Resultado);
    }

    [Fact]
    public void sin_salario_global_en_la_escala_usa_la_base()
    {
        var d = ReglaAumentoEscala.Decidir(Compuesto(300000m, aplicaGlobal: false));
        Assert.Equal(ResultadoAumento.Aumento, d.Resultado);
        Assert.Equal(840000m, d.MontoNuevo);
        Assert.Null(d.CompuestoAnterior);
        Assert.Null(d.CompuestoProyectado);
        Assert.Null(d.MontoGlobalCategoria);
    }

    [Fact]
    public void misma_base_es_SinCambio()
    {
        var d = ReglaAumentoEscala.Decidir(Compuesto(100000m, aplicaGlobal: false, baseNueva: 800000m));
        Assert.Equal(ResultadoAumento.SinCambio, d.Resultado);
        Assert.Equal(ClaseMovimiento.ActualizacionInformacion, d.Clase);
        Assert.Equal(800000m, d.MontoNuevo);
    }

    [Fact]
    public void global_igual_es_SinCambio()
    {
        var d = ReglaAumentoEscala.Decidir(new(EsquemaSalarial.Global, 1050000m, null, 1050000m, true, null, null));
        Assert.Equal(ResultadoAumento.SinCambio, d.Resultado);
        Assert.Equal(ClaseMovimiento.ActualizacionInformacion, d.Clase);
        Assert.Equal(1050000m, d.MontoNuevo);
    }

    [Fact]
    public void base_menor_no_baja_el_salario()
    {
        var d = ReglaAumentoEscala.Decidir(Compuesto(100000m, aplicaGlobal: false, baseNueva: 790000m));
        Assert.Equal(ResultadoAumento.SinCambio, d.Resultado);
        Assert.Equal(800000m, d.MontoNuevo);
    }

    // ----- Revision final (API I-3 / infra C1): tambien al evaluar el traslado, sin aumento no hay "Aumento" -----

    [Fact]
    public void evaluando_traslado_misma_base_es_SinCambio_con_su_explicacion()
    {
        // Escala con aplica salario global y 0 % para el grupo: la base no cambia y el proyectado queda bajo el global.
        var d = ReglaAumentoEscala.Decidir(Compuesto(100000m, baseNueva: 800000m));
        Assert.Equal(new DecisionAumento(ResultadoAumento.SinCambio, ClaseMovimiento.ActualizacionInformacion, EsquemaSalarial.Compuesto,
            800000m, 900000m, 900000m, 1050000m), d);
    }

    [Fact]
    public void evaluando_traslado_base_menor_no_baja_el_salario()
    {
        var d = ReglaAumentoEscala.Decidir(Compuesto(100000m, baseNueva: 790000m));
        Assert.Equal(new DecisionAumento(ResultadoAumento.SinCambio, ClaseMovimiento.ActualizacionInformacion, EsquemaSalarial.Compuesto,
            800000m, 900000m, 890000m, 1050000m), d);
    }

    [Fact]
    public void traslado_con_global_igual_al_reconocido_es_SinCambio()
    {
        // Base igual al global y sin pluses: trasladarse no aumenta nada; queda en Compuesto con el mismo monto.
        var d = ReglaAumentoEscala.Decidir(new(EsquemaSalarial.Compuesto, 1050000m, 1050000m, 1050000m, true, 0m, 0m));
        Assert.Equal(new DecisionAumento(ResultadoAumento.SinCambio, ClaseMovimiento.ActualizacionInformacion, EsquemaSalarial.Compuesto,
            1050000m, 1050000m, 1050000m, 1050000m), d);
    }

    [Fact]
    public void redondeo_mitad_lejos_de_cero() =>
        Assert.Equal(840000.01m, ReglaAumentoEscala.Decidir(Compuesto(100000m, aplicaGlobal: false, baseNueva: 840000.005m)).MontoNuevo);

    [Fact]
    public void falta_el_monto_que_la_rama_necesita_lanza_ArgumentException()
    {
        // Global sin GlobalNuevo.
        Assert.Throws<ArgumentException>(() =>
            ReglaAumentoEscala.Decidir(new(EsquemaSalarial.Global, 1000000m, 1100000m, null, true, null, null)));
        // Compuesto sin BaseNueva.
        Assert.Throws<ArgumentException>(() =>
            ReglaAumentoEscala.Decidir(new(EsquemaSalarial.Compuesto, 800000m, null, 1050000m, true, 100000m, 100000m)));
        // Compuesto que evalua el traslado sin pluses (anterior o proyectado).
        Assert.Throws<ArgumentException>(() =>
            ReglaAumentoEscala.Decidir(new(EsquemaSalarial.Compuesto, 800000m, 840000m, 1050000m, true, null, 100000m)));
        Assert.Throws<ArgumentException>(() =>
            ReglaAumentoEscala.Decidir(new(EsquemaSalarial.Compuesto, 800000m, 840000m, 1050000m, true, 100000m, null)));
        // Sin traslado los pluses no se exigen.
        Assert.Equal(ResultadoAumento.Aumento,
            ReglaAumentoEscala.Decidir(new(EsquemaSalarial.Compuesto, 800000m, 840000m, 1050000m, false, null, null)).Resultado);
    }

    [Fact]
    public void EvaluaTraslado_solo_compuesto_con_global_en_escala_y_categoria()
    {
        Assert.True(ReglaAumentoEscala.EvaluaTraslado(EsquemaSalarial.Compuesto, true, 1m));
        Assert.False(ReglaAumentoEscala.EvaluaTraslado(EsquemaSalarial.Global, true, 1m));
        Assert.False(ReglaAumentoEscala.EvaluaTraslado(EsquemaSalarial.Compuesto, false, 1m));
        Assert.False(ReglaAumentoEscala.EvaluaTraslado(EsquemaSalarial.Compuesto, true, null));
    }
}
