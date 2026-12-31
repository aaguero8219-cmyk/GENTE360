using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Dominio.Planillas.Pluses;
using Xunit;

namespace Gente360.Pruebas.Unidad.Planillas;

public class MotorRebajosTests
{
    private static readonly ConceptoPago Salario = new(1, "SAL", "Salario", true, true, true, true, true, 1);
    private static ConceptoPago C(int orden, string cod) => new(100 + orden, cod, cod, false, false, false, false, true, orden);
    private static DateOnly D(string s) => DateOnly.Parse(s);
    private static readonly PeriodoCalculo Mes = new(D("2027-01-01"), D("2027-01-31"), FrecuenciaPago.Mensual, 1);
    private static readonly PeriodoCalculo Q1 = new(D("2027-01-01"), D("2027-01-15"), FrecuenciaPago.Quincenal, 1);
    private static readonly ParametrosPeriodo P = ParametrosReferencia.ConRebajos();

    private static RebajoInsumo R(long id, string cod, int orden, ClaseRebajo clase, FormaRebajo forma, decimal? monto = null, decimal? tasa = null,
        decimal? saldo = null, string recibido = "2026-05-01", string hasta = "2027-12-31", decimal? minAlRecibir = null)
        => new(id, C(orden, cod), clase, forma, monto, tasa, saldo, D(recibido), D("2027-01-01"), D(hasta), minAlRecibir);

    private static InsumosPersona I(decimal b, bool cuenta = true, params RebajoInsumo[] rebajos) =>
        new(1, [new TramoNombramiento(1, D("2027-01-01"), D("2027-01-31"), 1m, b, EsquemaSalarial.Compuesto)], null, Salario, [], [], [], 0, 0, cuenta, rebajos);

    private static decimal Aplicado(ResultadoCalculo r, string cod) => r.Lineas.Single(l => l.Clase == ClaseLinea.Rebajo && l.Origen == cod).Monto;
    private static decimal Solicitado(ResultadoCalculo r, string cod) => r.Lineas.Single(l => l.Clase == ClaseLinea.Rebajo && l.Origen == cod).MontoSolicitado!.Value;

    [Fact]
    public void Parte_embargable_salario_medio() =>
        Assert.Equal(175772.50m, AplicadorRebajos.ParteEmbargable(1_272_550m, 284_730m, 0.125m, 0.25m, 3m));

    [Fact]
    public void R1_pension_y_embargo_parcial()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "PEN", 1, ClaseRebajo.PensionAlimentaria, FormaRebajo.MontoFijo, 600_000m),
            R(2, "EMB", 2, ClaseRebajo.Embargo, FormaRebajo.MontoFijo, 100_000m)), P, Mes);
        Assert.False(r.ConError, r.CodigoError);
        Assert.Equal(600000.00m, Aplicado(r, "PEN"));
        Assert.Equal(48477.50m, Aplicado(r, "EMB"));
        Assert.Contains("rebajo_parcial", r.Alertas);
        Assert.Equal(624072.50m, r.Neto);
        Assert.Equal(648477.50m, r.OtrasRebajas);
    }

    [Fact]
    public void R2_dos_embargos_por_orden()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(2, "EMB_B", 2, ClaseRebajo.Embargo, FormaRebajo.ParteEmbargable, saldo: 500_000m, recibido: "2026-08-01"),
            R(1, "EMB_A", 1, ClaseRebajo.Embargo, FormaRebajo.MontoFijo, 150_000m, recibido: "2026-05-01")), P, Mes);
        Assert.Equal(150000.00m, Aplicado(r, "EMB_A"));
        Assert.Equal(25772.50m, Aplicado(r, "EMB_B"));
        Assert.DoesNotContain("rebajo_parcial", r.Alertas);
        Assert.DoesNotContain("rebajo_no_aplicado", r.Alertas);
        Assert.Equal(1096777.50m, r.Neto);
    }

    [Fact]
    public void R3_voluntaria_no_cabe()
    {
        var r = MotorPlanilla.Calcular(I(923_000m, true,
            R(1, "PEN", 1, ClaseRebajo.PensionAlimentaria, FormaRebajo.Porcentaje, tasa: 0.50m),
            R(2, "ASO", 1, ClaseRebajo.Voluntario, FormaRebajo.MontoFijo, 150_000m),
            R(3, "CRE", 2, ClaseRebajo.Voluntario, FormaRebajo.MontoFijo, 20_000m)), P, Mes);
        Assert.Equal(411519.55m, Aplicado(r, "PEN"));
        Assert.Equal(126789.55m, Aplicado(r, "ASO"));
        Assert.Equal(0.00m, Aplicado(r, "CRE"));
        Assert.Contains("rebajo_parcial", r.Alertas);
        Assert.Contains("rebajo_no_aplicado", r.Alertas);
        Assert.Equal(284730.00m, r.Neto);
    }

    [Fact]
    public void R4_saldo_menor_que_cuota()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "CRE", 1, ClaseRebajo.Voluntario, FormaRebajo.MontoFijo, 50_000m, saldo: 30_000m)), P, Mes);
        Assert.Equal(30000.00m, Solicitado(r, "CRE"));
        Assert.Equal(30000.00m, Aplicado(r, "CRE"));
        Assert.DoesNotContain("rebajo_parcial", r.Alertas);
        Assert.Equal(1242550.00m, r.Neto);
    }

    [Fact]
    public void R5_quincena_prorratea_minimo()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "CRE", 1, ClaseRebajo.Voluntario, FormaRebajo.MontoFijo, 1_000_000m)), P, Q1);
        Assert.False(r.ConError, r.CodigoError);
        Assert.Equal(500000.00m, Solicitado(r, "CRE"));
        Assert.Equal(493910.00m, Aplicado(r, "CRE"));
        Assert.Contains("rebajo_parcial", r.Alertas);
        Assert.Equal(142365.00m, r.Neto);
    }

    [Fact]
    public void Pension_que_no_cabe_requiere_revision()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "PEN", 1, ClaseRebajo.PensionAlimentaria, FormaRebajo.MontoFijo, 900_000m)), P, Mes);
        Assert.Equal(636275.00m, Aplicado(r, "PEN"));
        Assert.Contains("pension_parcial", r.Alertas);
        Assert.True(r.RequiereRevision);
    }

    [Fact]
    public void Rebajo_que_termina_a_mitad_de_mes()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "CRE", 1, ClaseRebajo.Voluntario, FormaRebajo.MontoFijo, 30_000m, hasta: "2027-01-15")), P, Mes);
        Assert.Equal(15000.00m, Solicitado(r, "CRE"));
    }

    [Fact]
    public void Sin_minimo_aprobado_con_embargo()
    {
        var sinMin = ParametrosReferencia.ConRebajos(minimo: null);
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "EMB", 1, ClaseRebajo.Embargo, FormaRebajo.MontoFijo, 100_000m)), sinMin, Mes);
        Assert.True(r.ConError);
        Assert.Equal("parametro_no_aprobado", r.CodigoError);
        Assert.Empty(r.Lineas);

        var sana = MotorPlanilla.Calcular(I(1_500_000m), sinMin, Mes);
        Assert.False(sana.ConError, sana.CodigoError);
        Assert.Equal(1272550.00m, sana.Neto);
    }

    [Fact]
    public void Sin_cuenta_y_neto_cero()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, false,
            R(1, "PEN", 1, ClaseRebajo.PensionAlimentaria, FormaRebajo.Porcentaje, tasa: 1m)),
            ParametrosReferencia.ConRebajos(pensionTope: 1m), Mes);
        Assert.False(r.ConError, r.CodigoError);
        // PENSION_TOPE=1 (variante): con el tope propuesto de 0.50 una pension nunca deja el neto en 0.
        Assert.Equal(1272550.00m, Aplicado(r, "PEN"));
        Assert.Equal(0.00m, r.Neto);
        Assert.Contains("cuenta_ausente", r.Alertas);
    }

    [Fact]
    public void Neto_bajo_minimo_por_ley()
    {
        var r = MotorPlanilla.Calcular(I(250_000m), P, Mes);
        Assert.False(r.ConError, r.CodigoError);
        Assert.Contains("neto_bajo_minimo", r.Alertas);
    }

    [Fact]
    public void Embargo_usa_su_propio_minimo_al_recibir()
    {
        // Minimo mayor al recibir: la parte embargable baja.
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "EMB", 1, ClaseRebajo.Embargo, FormaRebajo.ParteEmbargable, saldo: 1_000_000m, minAlRecibir: 300_000m)), P, Mes);
        Assert.Equal(AplicadorRebajos.ParteEmbargable(1_272_550m, 300_000m, 0.125m, 0.25m, 3m), Aplicado(r, "EMB"));
    }

    [Fact]
    public void Pension_porcentaje_prorrateada_por_dias_activos()
    {
        // 1.272.550 x 0.50 x 15/30 = 318137.50; el tope (0.50 x 1.272.550 = 636275) no limita.
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "PEN", 1, ClaseRebajo.PensionAlimentaria, FormaRebajo.Porcentaje, tasa: 0.50m, hasta: "2027-01-15")), P, Mes);
        Assert.Equal(318137.50m, Solicitado(r, "PEN"));
        Assert.Equal(318137.50m, Aplicado(r, "PEN"));
    }

    [Fact]
    public void Parte_embargable_en_cero_alerta_no_aplicado()
    {
        // Base 280.000: neto legal < minimo 284.730, la parte embargable es 0.
        var r = MotorPlanilla.Calcular(I(280_000m, true,
            R(1, "EMB", 1, ClaseRebajo.Embargo, FormaRebajo.ParteEmbargable, saldo: 100_000m)), P, Mes);
        Assert.Equal(0.00m, Aplicado(r, "EMB"));
        Assert.Contains("rebajo_no_aplicado", r.Alertas);
    }

    [Fact]
    public void Rebajo_con_valor_requerido_nulo_es_invalido()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "PEN", 1, ClaseRebajo.PensionAlimentaria, FormaRebajo.Porcentaje)), P, Mes);
        Assert.True(r.ConError);
        Assert.Equal("rebajo_invalido", r.CodigoError);
        Assert.Empty(r.Lineas);
    }

    [Fact]
    public void Embargo_monto_fijo_en_quincena_prorratea_limites()
    {
        // Neto legal quincena 636.275, minimo 142.365 (284.730 x 0.5), techo 427.095.
        // (427.095 - 142.365) x 0.125 = 35.591,25; (636.275 - 427.095) x 0.25 = 52.295 -> 87.886,25.
        // Solicitado 1.000.000 x 15/30 = 500.000; aplicado 87.886,25; neto 636.275 - 87.886,25 = 548.388,75.
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "EMB", 1, ClaseRebajo.Embargo, FormaRebajo.MontoFijo, 1_000_000m)), P, Q1);
        Assert.Equal(500000.00m, Solicitado(r, "EMB"));
        Assert.Equal(87886.25m, Aplicado(r, "EMB"));
        Assert.Contains("rebajo_parcial", r.Alertas);
        Assert.Equal(548388.75m, r.Neto);
    }

    [Fact]
    public void Pension_porcentaje_en_quincena()
    {
        // 0.50 x neto legal de la quincena 636.275 = 318.137,50 (dias activos = dias del periodo).
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "PEN", 1, ClaseRebajo.PensionAlimentaria, FormaRebajo.Porcentaje, tasa: 0.50m)), P, Q1);
        Assert.Equal(318137.50m, Aplicado(r, "PEN"));
        Assert.Equal(318137.50m, r.Neto);
    }

    [Fact]
    public void Dos_pensiones_comparten_el_tope()
    {
        // Tope 0.50 x 1.272.550 = 636.275. La mas antigua toma 400.000; la segunda queda en 236.275 (parcial).
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(2, "PEN_B", 2, ClaseRebajo.PensionAlimentaria, FormaRebajo.MontoFijo, 400_000m, recibido: "2026-08-01"),
            R(1, "PEN_A", 1, ClaseRebajo.PensionAlimentaria, FormaRebajo.MontoFijo, 400_000m, recibido: "2026-05-01")), P, Mes);
        Assert.Equal(400000.00m, Aplicado(r, "PEN_A"));
        Assert.Equal(236275.00m, Aplicado(r, "PEN_B"));
        Assert.Contains("pension_parcial", r.Alertas);
        Assert.Equal(636275.00m, r.Neto);
    }

    [Fact]
    public void Parte_embargable_vigente_medio_periodo_se_prorratea_por_dias()
    {
        // Mes completo: parte embargable 175.772,50; la rebaja rige del 1 al 15 -> 15/30.
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "EMB", 1, ClaseRebajo.Embargo, FormaRebajo.ParteEmbargable, saldo: 500_000m, hasta: "2027-01-15", minAlRecibir: 284_730m)), P, Mes);
        Assert.False(r.ConError, r.CodigoError);
        Assert.Equal(87886.25m, Aplicado(r, "EMB"));
    }

    [Fact]
    public void Embargo_sin_minimo_a_la_fecha_de_recibido_alerta()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "EMB", 1, ClaseRebajo.Embargo, FormaRebajo.MontoFijo, 10_000m)), P, Mes);
        Assert.False(r.ConError, r.CodigoError);
        Assert.Contains("minimo_inembargable_al_recibir_ausente", r.Alertas);
        Assert.Equal(10000.00m, Aplicado(r, "EMB"));
    }

    [Fact]
    public void Embargo_con_minimo_a_la_fecha_de_recibido_no_alerta()
    {
        var r = MotorPlanilla.Calcular(I(1_500_000m, true,
            R(1, "EMB", 1, ClaseRebajo.Embargo, FormaRebajo.MontoFijo, 10_000m, minAlRecibir: 284_730m)), P, Mes);
        Assert.DoesNotContain("minimo_inembargable_al_recibir_ausente", r.Alertas);
    }
}
