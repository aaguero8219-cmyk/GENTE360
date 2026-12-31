using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Dominio.Planillas.Pluses;
using Xunit;

namespace Gente360.Pruebas.Unidad.Planillas;

public class MotorBrutoTests
{
    private static readonly ConceptoPago Salario = new(1, "SAL", "Salario", true, true, true, true, true, 1);
    private static readonly ConceptoPago Anual = new(2, "ANU", "Anualidades", true, true, true, true, true, 2);
    private static readonly ConceptoPago Carrera = new(3, "CAR", "Carrera", true, true, true, true, true, 3);
    private static readonly ConceptoPago Manual = new(4, "MAN", "Manual", false, true, false, false, true, 4);
    private static readonly ConceptoPago NoGlobal = new(5, "NG", "NoGlobal", true, true, true, true, false, 5);
    private static DateOnly D(string s) => DateOnly.Parse(s);
    private static readonly PeriodoCalculo Mes = new(D("2027-01-01"), D("2027-01-31"), FrecuenciaPago.Mensual, 1);
    private static readonly ParametrosPeriodo P = ParametrosReferencia.Crear();

    private static TramoNombramiento T(string d = "2027-01-01", string h = "2027-01-31", decimal? j = 1m, decimal? b = 1_500_000m,
        EsquemaSalarial? e = EsquemaSalarial.Compuesto, long id = 1) => new(id, D(d), D(h), j, b, e);

    private static InsumosPersona I(IReadOnlyList<TramoNombramiento> t, IReadOnlyList<ComponenteTramo>? c = null,
        IReadOnlyList<CarreraTramo>? ca = null, IReadOnlyList<PagoManual>? pm = null, EsquemaSalarial? perfil = null) =>
        new(1, t, perfil, Salario, c ?? [], ca ?? [], pm ?? [], 0, 0, true, []);

    private static ComponenteTramo C(decimal? monto, EstadoPlusPuesto? e = EstadoPlusPuesto.SegunPersona, ConceptoPago? c = null, bool sinConcepto = false) =>
        new(1, D("2027-01-01"), D("2027-12-31"), monto, e, sinConcepto ? null : c ?? Anual);

    [Fact]
    public void Mes_completo_paga_base() =>
        Assert.Equal(1_500_000.00m, MotorPlanilla.Calcular(I([T()]), P, Mes).Bruto);

    [Fact]
    public void Ingreso_dia_16() =>
        Assert.Equal(600_000.00m, MotorPlanilla.Calcular(I([T("2027-01-16", b: 1_200_000m)]), P, Mes).Bruto);

    private static CarreraTramo Car() => new(D("2027-01-01"), D("2027-12-31"), 17m, 2273m, Carrera);

    [Fact]
    public void Compuesto_con_carrera()
    {
        var r = MotorPlanilla.Calcular(I([T(b: 800_000m)], [C(120_000m)], [Car()]), P, Mes);
        Assert.Equal(958_641.00m, r.Bruto);
        var l = Assert.Single(r.Lineas, x => x.Descripcion == "Carrera");
        Assert.Equal(38_641.00m, l.Monto);
    }

    [Fact]
    public void Plus_puntos_del_puesto_no_duplica_carrera()
    {
        var sin = MotorPlanilla.Calcular(I([T(b: 800_000m)], [C(120_000m)], [Car()]), P, Mes);
        var con = MotorPlanilla.Calcular(I([T(b: 800_000m)], [C(120_000m), C(null, EstadoPlusPuesto.SegunCarrera, Carrera)], [Car()]), P, Mes);
        Assert.Equal(sin.Lineas.Count, con.Lineas.Count);
        Assert.Equal(958_641.00m, con.Bruto);
    }

    [Fact]
    public void Punto_que_vence_el_15()
    {
        var car = new CarreraTramo(D("2027-01-01"), D("2027-01-15"), 10m, 2273m, Carrera);
        var r = MotorPlanilla.Calcular(I([T(b: 800_000m)], ca: [car]), P, Mes);
        Assert.Equal(11_365.00m, Assert.Single(r.Lineas, x => x.Descripcion == "Carrera").Monto);
    }

    [Fact]
    public void Dos_nombramientos_en_el_periodo()
    {
        var r = MotorPlanilla.Calcular(I([T("2027-01-01", "2027-01-10", b: 900_000m, id: 1), T("2027-01-20", "2027-01-31", b: 900_000m, id: 2)]), P, Mes);
        Assert.False(r.ConError);
        Assert.Equal(630_000.00m, r.Bruto);
    }

    [Fact]
    public void Error_sin_escala() => Assert.Equal("sin_escala", Err(I([T(b: null)])));
    [Fact]
    public void Error_jornada() => Assert.Equal("jornada_sin_proporcion", Err(I([T(j: null)])));
    [Fact]
    public void Error_plus_sin_concepto() => Assert.Equal("plus_sin_concepto", Err(I([T()], [C(1000m, sinConcepto: true)])));
    [Theory]
    [InlineData(EstadoPlusPuesto.SinValores)]
    [InlineData(EstadoPlusPuesto.SinEscala)]
    public void Error_plus_sin_valor(EstadoPlusPuesto e) => Assert.Equal("plus_sin_valor", Err(I([T()], [C(null, e)])));
    [Fact]
    public void Error_global_concepto_no_permitido() =>
        Assert.Equal("componente_no_permitido_en_global", Err(I([T(e: EsquemaSalarial.Global)], [C(1000m, c: NoGlobal)])));
    [Fact]
    public void Error_global_estado_no_aplica() =>
        Assert.Equal("componente_no_permitido_en_global", Err(I([T(e: EsquemaSalarial.Global)], [C(null, EstadoPlusPuesto.NoAplicaSalarioGlobal)])));
    [Fact]
    public void Error_esquema_inconsistente() =>
        Assert.Equal("esquema_inconsistente", Err(I([T()], perfil: EsquemaSalarial.Global)));

    private static string? Err(InsumosPersona i)
    {
        var r = MotorPlanilla.Calcular(i, P, Mes);
        Assert.True(r.ConError);
        Assert.Empty(r.Lineas);
        return r.CodigoError;
    }

    [Fact]
    public void Solo_informativo_no_genera_linea()
    {
        var r = MotorPlanilla.Calcular(I([T()], [C(null, EstadoPlusPuesto.SoloInformativo)]), P, Mes);
        Assert.False(r.ConError);
        Assert.Single(r.Lineas, l => l.Clase == ClaseLinea.Pago);
    }

    [Fact]
    public void Pago_manual_en_el_periodo()
    {
        var r = MotorPlanilla.Calcular(I([T()], pm: [new PagoManual(9, D("2027-01-15"), 75_000m, Manual)]), P, Mes);
        var l = Assert.Single(r.Lineas, x => x.Origen == "PagoManual");
        Assert.Equal(75_000.00m, l.Monto);
        Assert.False(l.Cotiza); Assert.True(l.GravaRenta);
        Assert.Equal(1_575_000.00m, r.Bruto);
    }

    private static ComponenteTramo CDesde(string d, long id = 7) => new(id, D(d), D("2027-12-31"), 1000m, EstadoPlusPuesto.SegunPersona, Anual);

    [Fact]
    public void Mes_completo_base_con_centavos_no_deriva_por_componente_que_inicia_el_16()
    {
        var r = MotorPlanilla.Calcular(I([T(b: 100.01m)], [CDesde("2027-01-16")]), P, Mes);
        Assert.Equal(100.01m, Assert.Single(r.Lineas, x => x.Origen == "Escala").Monto);
    }

    [Fact]
    public void Base_con_dos_cambios_de_componente_suma_exacto()
    {
        var r = MotorPlanilla.Calcular(I([T(b: 100.00m)], [CDesde("2027-01-11", 7), CDesde("2027-01-21", 8)]), P, Mes);
        Assert.Equal(100.00m, r.Lineas.Where(x => x.Origen == "Escala").Sum(x => x.Monto));
    }

    [Fact]
    public void Un_nombramiento_partido_en_tramos_contiguos_se_funde()
    {
        var r = MotorPlanilla.Calcular(I([T("2027-01-01", "2027-01-15", b: 100.01m, id: 1), T("2027-01-16", "2027-01-31", b: 100.01m, id: 1)]), P, Mes);
        Assert.Equal(100.01m, Assert.Single(r.Lineas, x => x.Origen == "Escala").Monto);
    }

    [Fact]
    public void Nombramientos_distintos_contiguos_se_pagan_por_nombramiento()
    {
        // Ruling C1: el pago base se atribuye por nombramiento; solo se funden tramos contiguos del MISMO nombramiento.
        // Con dos nombramientos seguidos de igual base cada uno se redondea por separado: puede haber 0.01 de diferencia
        // contra el monto mensual (aqui 50.01 + 50.01 = 100.02 sobre 100.01). Diferencia aceptada por el ruling.
        var r = MotorPlanilla.Calcular(I([T("2027-01-01", "2027-01-15", b: 100.01m, id: 1), T("2027-01-16", "2027-01-31", b: 100.01m, id: 2)]), P, Mes);
        Assert.Equal(2, r.Lineas.Count(x => x.Origen == "Escala"));
        Assert.Equal(100.02m, r.Bruto);
    }

    [Fact]
    public void Dos_nombramientos_simultaneos_media_jornada_pagan_la_base_completa()
    {
        var r = MotorPlanilla.Calcular(I([T(j: 0.5m, b: 500_000m, id: 1), T(j: 0.5m, b: 500_000m, id: 2)]), P, Mes);
        Assert.False(r.ConError, r.CodigoError);
        Assert.Equal(2, r.Lineas.Count(x => x.Origen == "Escala"));
        Assert.Equal(500_000.00m, r.Bruto);
    }

    [Fact]
    public void Simultaneos_componentes_por_nombramiento_y_carrera_una_vez()
    {
        var r = MotorPlanilla.Calcular(I([T(j: 0.5m, b: 800_000m, id: 1), T(j: 0.5m, b: 800_000m, id: 2)], [C(120_000m)], [Car()]), P, Mes);
        Assert.False(r.ConError, r.CodigoError);
        var comps = r.Lineas.Where(x => x.Origen == "Componente").ToList();
        Assert.Equal(2, comps.Count);
        Assert.All(comps, x => Assert.Equal(60_000.00m, x.Monto));
        Assert.Equal(38_641.00m, Assert.Single(r.Lineas, x => x.Origen == "Carrera").Monto);
        Assert.Equal(958_641.00m, r.Bruto);
    }

    [Fact]
    public void Carrera_con_jornadas_que_suman_mas_de_uno_se_topa_en_uno()
    {
        var r = MotorPlanilla.Calcular(I([T(j: 1m, b: 800_000m, id: 1), T(j: 0.5m, b: 400_000m, id: 2)], [C(120_000m)], [Car()]), P, Mes);
        Assert.False(r.ConError, r.CodigoError);
        Assert.Equal(180_000.00m, r.Lineas.Where(x => x.Origen == "Componente").Sum(x => x.Monto));
        Assert.Equal(38_641.00m, Assert.Single(r.Lineas, x => x.Origen == "Carrera").Monto);
    }

    [Fact]
    public void Carrera_sigue_la_suma_de_jornadas_vigentes_por_tramo()
    {
        // 1-15: 0,5 + 0,5 = 1; 16-31: solo 0,5.
        var r = MotorPlanilla.Calcular(I([T("2027-01-01", "2027-01-15", j: 0.5m, b: 800_000m, id: 1), T(j: 0.5m, b: 800_000m, id: 2)], ca: [Car()]), P, Mes);
        Assert.False(r.ConError, r.CodigoError);
        Assert.Equal(19_320.50m + 9_660.25m, r.Lineas.Where(x => x.Origen == "Carrera").Sum(x => x.Monto));
    }

    [Fact]
    public void Carrera_media_jornada() =>
        Assert.Equal(19_320.50m, Assert.Single(MotorPlanilla.Calcular(I([T(j: 0.5m, b: 800_000m)], ca: [Car()]), P, Mes).Lineas, x => x.Origen == "Carrera").Monto);

    private static readonly ConceptoPago CarreraNoGlobal = new(6, "CARNG", "Carrera", true, true, true, true, false, 6);

    [Fact]
    public void Error_global_con_carrera_no_permitida() =>
        Assert.Equal("componente_no_permitido_en_global",
            Err(I([T(e: EsquemaSalarial.Global)], ca: [new CarreraTramo(D("2027-01-01"), D("2027-12-31"), 17m, 2273m, CarreraNoGlobal)])));

    [Fact]
    public void Global_con_carrera_fuera_del_periodo_no_falla()
    {
        var car = new CarreraTramo(D("2027-02-01"), D("2027-12-31"), 17m, 2273m, CarreraNoGlobal);
        Assert.False(MotorPlanilla.Calcular(I([T(e: EsquemaSalarial.Global)], ca: [car]), P, Mes).ConError);
    }

    [Fact]
    public void Montos_distintos_dan_dos_lineas()
    {
        var r = MotorPlanilla.Calcular(I([T("2027-01-01", "2027-01-15", b: 100m, id: 1), T("2027-01-16", "2027-01-31", b: 200m, id: 2)]), P, Mes);
        Assert.Equal(2, r.Lineas.Count(x => x.Origen == "Escala"));
        Assert.Equal(150m, r.Bruto);
    }

    [Fact]
    public void No_aplica_global_en_compuesto_sin_valor_es_plus_sin_valor() =>
        Assert.Equal("plus_sin_valor", Err(I([T(e: EsquemaSalarial.Compuesto)], [C(null, EstadoPlusPuesto.NoAplicaSalarioGlobal)])));

    [Fact]
    public void Tramo_de_solo_el_31_no_genera_linea()
    {
        var r = MotorPlanilla.Calcular(I([T("2027-01-31", "2027-01-31")]), P, Mes);
        Assert.False(r.ConError);
        Assert.Empty(r.Lineas.Where(l => l.Clase == ClaseLinea.Pago));
        Assert.Equal(0m, r.Bruto);
    }
}
