using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Xunit;

namespace Gente360.Pruebas.Unidad.Planillas;

/// <summary>Contrato que el armador agrega al motor puro (Inc 35 Task 6): ErrorInsumos, quincena anterior y parametros que cambian.</summary>
public class MotorInsumosArmadoTests
{
    private static readonly ConceptoPago Salario = new(1, "SAL", "Salario", true, true, true, true, true, 1);
    private static DateOnly D(string s) => DateOnly.Parse(s);
    private static readonly PeriodoCalculo Q1 = new(D("2027-03-01"), D("2027-03-15"), FrecuenciaPago.Quincenal, 1);
    private static readonly PeriodoCalculo Q2 = new(D("2027-03-16"), D("2027-03-31"), FrecuenciaPago.Quincenal, 2);

    private static InsumosPersona I(PeriodoCalculo p, bool sinCalcular = false, bool conError = false, string? error = null, decimal baseAnt = 0, decimal retenido = 0) =>
        new(1, [new TramoNombramiento(1, p.Desde, p.Hasta, 1m, 3_000_000m, EsquemaSalarial.Compuesto)], null, Salario, [], [], [], 0, 0, true, [],
            baseAnt, retenido, sinCalcular, error, conError);

    [Fact]
    public void Error_de_insumos_deja_error_sin_lineas()
    {
        var r = MotorPlanilla.Calcular(I(Q1, error: "sin_concepto_base"), ParametrosReferencia.Crear(), Q1);
        Assert.True(r.ConError);
        Assert.Equal("sin_concepto_base", r.CodigoError);
        Assert.Empty(r.Lineas);
    }

    [Fact]
    public void Segunda_sin_primera_calcula_como_la_primera_y_avisa()
    {
        var sin = MotorPlanilla.Calcular(I(Q2, sinCalcular: true), ParametrosReferencia.Crear(), Q2);
        var primera = MotorPlanilla.Calcular(I(Q1), ParametrosReferencia.Crear(), Q1);
        Assert.Equal(primera.Renta, sin.Renta);
        Assert.Contains("quincena_anterior_sin_calcular", sin.Alertas);
    }

    [Fact]
    public void Segunda_con_primera_en_error_tiene_su_propia_alerta()
    {
        var r = MotorPlanilla.Calcular(I(Q2, conError: true), ParametrosReferencia.Crear(), Q2);
        Assert.Contains("quincena_anterior_con_error", r.Alertas);
        Assert.DoesNotContain("quincena_anterior_sin_calcular", r.Alertas);
    }

    [Fact]
    public void Parametro_usado_que_cambia_en_el_periodo_alerta_y_pide_revision()
    {
        var p = ParametrosReferencia.Crear() with { CambianEnPeriodo = new HashSet<string> { "SEM_OBRERO" } };
        var r = MotorPlanilla.Calcular(I(Q1), p, Q1);
        Assert.Contains("parametro_cambia_en_periodo", r.Alertas);
        Assert.True(r.RequiereRevision);
        var otro = MotorPlanilla.Calcular(I(Q1), ParametrosReferencia.Crear() with { CambianEnPeriodo = new HashSet<string> { "NO_USADO" } }, Q1);
        Assert.DoesNotContain("parametro_cambia_en_periodo", otro.Alertas);
        Assert.False(otro.RequiereRevision);
    }

    [Theory]
    [InlineData("2027-03-01", "2027-03-15", 1)]
    [InlineData("2027-03-16", "2027-03-31", 2)]
    [InlineData("2027-02-16", "2027-02-28", 2)]
    [InlineData("2027-03-05", "2027-03-20", 0)]
    public void NumeroEnMes_se_deriva_en_un_solo_lugar(string desde, string hasta, int esperado)
    {
        var per = new PeriodoPago { Frecuencia = FrecuenciaPago.Quincenal, Desde = D(desde), Hasta = D(hasta) };
        Assert.Equal(esperado, PeriodoCalculo.De(per).NumeroEnMes);
        Assert.Equal(1, PeriodoCalculo.De(new PeriodoPago { Frecuencia = FrecuenciaPago.Mensual, Desde = D("2027-03-01"), Hasta = D("2027-03-31") }).NumeroEnMes);
    }
}
