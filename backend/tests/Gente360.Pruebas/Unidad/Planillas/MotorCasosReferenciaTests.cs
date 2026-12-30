using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Dominio.Planillas.Pluses;
using Xunit;

namespace Gente360.Pruebas.Unidad.Planillas;

public class MotorCasosReferenciaTests
{
    private static readonly ConceptoPago Salario = new(1, "SAL", "Salario", true, true, true, true, true, 1);
    private static readonly ConceptoPago Anual = new(2, "ANU", "Anualidades", true, true, true, true, true, 2);
    private static readonly ConceptoPago Carrera = new(3, "CAR", "Carrera", true, true, true, true, true, 3);
    private static readonly ConceptoPago Manual = new(4, "MAN", "Manual", false, true, false, false, true, 4);
    private static DateOnly D(string s) => DateOnly.Parse(s);
    private static readonly PeriodoCalculo Mes = new(D("2027-01-01"), D("2027-01-31"), FrecuenciaPago.Mensual, 1);
    private static readonly ParametrosPeriodo P = ParametrosReferencia.Crear();

    private static InsumosPersona I(string desde, decimal b, int hijos = 0, int conyuge = 0, bool compuesto = false,
        string hasta = "2027-01-31", decimal baseAnt = 0, decimal retenida = 0, IReadOnlyList<PagoManual>? pm = null)
    {
        var t = new TramoNombramiento(1, D(desde), D(hasta), 1m, b, EsquemaSalarial.Compuesto);
        IReadOnlyList<ComponenteTramo> comp = compuesto
            ? [new ComponenteTramo(1, D("2027-01-01"), D("2027-12-31"), 120_000m, EstadoPlusPuesto.SegunPersona, Anual)] : [];
        IReadOnlyList<CarreraTramo> car = compuesto ? [new CarreraTramo(D("2027-01-01"), D("2027-12-31"), 17m, 2273m, Carrera)] : [];
        return new InsumosPersona(1, [t], null, Salario, comp, car, pm ?? [], hijos, conyuge, true, [], baseAnt, retenida);
    }

    private static void Casos(InsumosPersona i, decimal bruto, decimal cargas, decimal renta, decimal neto, decimal patronales)
    {
        var r = MotorPlanilla.Calcular(i, P, Mes);
        Assert.False(r.ConError, r.CodigoError);
        Assert.Equal(bruto, r.Bruto);
        Assert.Equal(cargas, r.CargasPersona);
        Assert.Equal(renta, r.Renta);
        Assert.Equal(neto, r.Neto);
        Assert.Equal(patronales, r.CargasPatronales);
        Assert.Equal(3, r.Lineas.Count(l => l.Clase == ClaseLinea.CargaPersona));
        Assert.Equal(10, r.Lineas.Count(l => l.Clase == ClaseLinea.CargaPatronal));
    }

    [Fact] public void Limite_exento() => Casos(I("2027-01-01", 923_000m), 923000.00m, 99960.90m, 0.00m, 823039.10m, 247640.90m);
    [Fact] public void Salario_medio() => Casos(I("2027-01-01", 1_500_000m), 1500000.00m, 162450.00m, 65000.00m, 1272550.00m, 402450.00m);
    [Fact] public void Medio_dos_hijos_y_conyuge() => Casos(I("2027-01-01", 1_500_000m, 2, 1), 1500000.00m, 162450.00m, 58960.00m, 1278590.00m, 402450.00m);
    [Fact] public void Tramo_superior() => Casos(I("2027-01-01", 5_000_000m), 5000000.00m, 541500.00m, 733500.00m, 3725000.00m, 1341500.00m);
    [Fact] public void Ingreso_dia_16() => Casos(I("2027-01-16", 1_200_000m), 600000.00m, 64980.00m, 0.00m, 535020.00m, 160980.00m);
    [Fact] public void Compuesto() => Casos(I("2027-01-01", 800_000m, compuesto: true), 958641.00m, 103820.83m, 3564.10m, 851256.07m, 257203.39m);
    [Fact] public void Redondeo() => Casos(I("2027-01-01", 987_654.33m), 987654.33m, 106962.96m, 6465.43m, 874225.94m, 264987.66m);

    [Fact]
    public void Renta_nunca_negativa_si_creditos_superan_impuesto()
    {
        var r = MotorPlanilla.Calcular(I("2027-01-01", 930_000m, 5, 1), P, Mes);
        Assert.Equal(0.00m, r.Renta);
    }

    [Fact]
    public void Quincenas_renta_proyectada()
    {
        var q1 = new PeriodoCalculo(D("2027-01-01"), D("2027-01-15"), FrecuenciaPago.Quincenal, 1);
        Assert.Equal(32_500.00m, MotorPlanilla.Calcular(I("2027-01-01", 1_500_000m), P, q1).Renta);
        var q2 = new PeriodoCalculo(D("2027-01-16"), D("2027-01-31"), FrecuenciaPago.Quincenal, 2);
        var pm = new[] { new PagoManual(9, D("2027-01-20"), 75_000m, Manual) };
        var r = MotorPlanilla.Calcular(I("2027-01-01", 1_500_000m, baseAnt: 750_000m, retenida: 32_500m, pm: pm), P, q2);
        Assert.Equal(43_750.00m, r.Renta);
    }

    [Fact]
    public void Frecuencia_no_soportada()
    {
        var sem = new PeriodoCalculo(D("2027-01-01"), D("2027-01-07"), FrecuenciaPago.Semanal, 1);
        var r = MotorPlanilla.Calcular(I("2027-01-01", 1_500_000m), P, sem);
        Assert.True(r.ConError);
        Assert.Equal("frecuencia_no_soportada", r.CodigoError);
    }

    [Fact]
    public void Tasa_faltante_es_parametro_no_aprobado()
    {
        var tasas = P.Tasas.Where(k => k.Key != "IMAS").ToDictionary(k => k.Key, k => k.Value);
        var r = MotorPlanilla.Calcular(I("2027-01-01", 1_500_000m), P with { Tasas = tasas }, Mes);
        Assert.Equal("parametro_no_aprobado", r.CodigoError);
    }

    [Fact]
    public void Renta_faltante_es_parametro_no_aprobado()
    {
        var r = MotorPlanilla.Calcular(I("2027-01-01", 1_500_000m), P with { Renta = null }, Mes);
        Assert.Equal("parametro_no_aprobado", r.CodigoError);
    }

    [Fact]
    public void Credito_faltante_solo_importa_si_hay_hijos()
    {
        var sin = P with { CreditoHijo = null };
        Assert.False(MotorPlanilla.Calcular(I("2027-01-01", 1_500_000m), sin, Mes).ConError);
        Assert.Equal("parametro_no_aprobado", MotorPlanilla.Calcular(I("2027-01-01", 1_500_000m, 1), sin, Mes).CodigoError);
    }

    [Fact]
    public void Alerta_parametro_sin_validar()
    {
        var r = MotorPlanilla.Calcular(I("2027-01-01", 1_500_000m), P with { SinValidar = new HashSet<string> { "IMAS" } }, Mes);
        Assert.Contains("parametro_sin_validar", r.Alertas);
    }

    [Fact]
    public void Q2_con_retencion_en_exceso_deja_renta_cero_y_alerta()
    {
        var q2 = new PeriodoCalculo(D("2027-01-16"), D("2027-01-31"), FrecuenciaPago.Quincenal, 2);
        var r = MotorPlanilla.Calcular(I("2027-01-16", 400_000m, baseAnt: 750_000m, retenida: 32_500m), P, q2);
        Assert.Equal(200_000.00m, r.Lineas.Where(l => l.Clase == ClaseLinea.Pago).Sum(l => l.Monto));
        Assert.Equal(0.00m, r.Renta);
        Assert.Contains("renta_retenida_en_exceso", r.Alertas);
        Assert.True(r.RequiereRevision);
    }

    [Fact]
    public void Linea_que_grava_renta_sin_cotizar_entra_solo_a_la_base_de_renta()
    {
        var pm = new[] { new PagoManual(9, D("2027-01-20"), 200_000m, Manual) };
        var r = MotorPlanilla.Calcular(I("2027-01-01", 1_500_000m, pm: pm), P, Mes);
        Assert.Equal(1_500_000m, r.Lineas.First(l => l.Clase == ClaseLinea.CargaPersona).Base);
        Assert.Equal(1_700_000m, r.Lineas.Single(l => l.Clase == ClaseLinea.Renta).Base);
    }
}
