using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;
using Gente360.Infraestructura.Carrera;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 17: filtro de salario global (spec 11). Reglas puras, sin BD.</summary>
public class ControlSalarioGlobalTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 25);
    private static readonly ControlSalarioGlobal Control = new();

    private static CategoriaSalarial Compuesta(decimal? global = 1_000_000m) => new() { Tipo = TipoCategoriaSalarial.BaseMasPluses, MontoGlobal = global };
    private static SalarioReferencia Ref(decimal compuesto, DateOnly? corte = null) => new() { SalarioCompuestoTotal = compuesto, FechaCorte = corte ?? new(2026, 11, 30), Fuente = "planilla" };

    [Fact]
    public void Global_no_recibe_puntos()
    {
        var r = Control.Evaluar(1, 5, new CategoriaSalarial { Tipo = TipoCategoriaSalarial.Global, MontoGlobal = 900_000m }, Ref(500_000m), 1000m, Hoy);
        Assert.Equal(DecisionGlobal.NoRecibePuntos, r.Decision);
        Assert.False(r.PermiteOtorgar);
    }

    [Fact]
    public void Compuesto_mayor_al_global_bloquea_nuevos()
    {
        var r = Control.Evaluar(1, 1, Compuesta(), Ref(1_100_000m), 1000m, Hoy);
        Assert.Equal(DecisionGlobal.BloqueaNuevos, r.Decision);
        Assert.False(r.PermiteOtorgar);
    }

    [Fact]
    public void Compuesto_igual_al_global_pasa_a_global()
    {
        var r = Control.Evaluar(1, 1, Compuesta(), Ref(1_000_000m), 1000m, Hoy);
        Assert.Equal(DecisionGlobal.PasaASalarioGlobal, r.Decision);
    }

    [Fact]
    public void Puntos_que_superan_el_global_remiten_a_resolucion()
    {
        var r = Control.Evaluar(1, 10, Compuesta(), Ref(995_000m), 1000m, Hoy); // 995.000 + 10.000 = 1.005.000
        Assert.Equal(DecisionGlobal.RemiteAResolucion, r.Decision);
        Assert.Equal(5_000m, r.Excedente);
        Assert.False(r.PermiteOtorgar);
    }

    [Fact]
    public void Puntos_que_caben_bajo_el_global_se_permiten_incluso_justo_en_el_tope()
    {
        Assert.Equal(DecisionGlobal.Permite, Control.Evaluar(1, 4, Compuesta(), Ref(995_000m), 1000m, Hoy).Decision);
        Assert.Equal(DecisionGlobal.Permite, Control.Evaluar(1, 5, Compuesta(), Ref(995_000m), 1000m, Hoy).Decision); // = global exacto
    }

    [Fact]
    public void Salario_referencia_con_mas_de_seis_meses_pide_actualizar()
    {
        var r = Control.Evaluar(1, 1, Compuesta(), Ref(500_000m, new DateOnly(2026, 6, 24)), 1000m, Hoy); // 6 meses y 1 dia
        Assert.Equal(DecisionGlobal.ReferenciaVencida, r.Decision);
        Assert.True(r.RequiereActualizarReferencia);

        var ok = Control.Evaluar(1, 1, Compuesta(), Ref(500_000m, new DateOnly(2026, 6, 25)), 1000m, Hoy); // exactamente 6 meses: vigente
        Assert.False(ok.RequiereActualizarReferencia);
        Assert.Equal(DecisionGlobal.Permite, ok.Decision);
    }

    [Fact]
    public void Sin_referencia_o_sin_monto_global_no_decide()
    {
        var sinRef = Control.Evaluar(1, 1, Compuesta(), null, 1000m, Hoy);
        Assert.Equal(DecisionGlobal.SinDatos, sinRef.Decision);
        Assert.True(sinRef.RequiereActualizarReferencia);
        Assert.Equal(DecisionGlobal.SinDatos, Control.Evaluar(1, 1, Compuesta(null), Ref(1m), 1000m, Hoy).Decision);
        Assert.Equal(DecisionGlobal.SinDatos, Control.Evaluar(1, 1, null, Ref(1m), 1000m, Hoy).Decision);
    }
}
