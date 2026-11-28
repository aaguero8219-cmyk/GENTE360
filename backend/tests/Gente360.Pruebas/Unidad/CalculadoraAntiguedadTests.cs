using Gente360.Dominio.Expediente.Antiguedad;

namespace Gente360.Pruebas.Unidad;

public class CalculadoraAntiguedadTests
{
    private static DateOnly F(string s) => DateOnly.Parse(s);

    private static PeriodoNoComputable Lic(string desde, string? hasta) =>
        new() { Desde = F(desde), Hasta = hasta is null ? null : F(hasta) };

    private static (int, int, int, int) Tupla(Antiguedad a) => (a.Anios, a.Meses, a.Semanas, a.Dias);

    [Fact]
    public void Antiguedad_exacta_sin_licencias()
    {
        // 2020-01-15 -> 2023-03-30: 3 anios, 2 meses (hasta 2023-03-15) y 15 dias = 2 semanas + 1 dia
        var a = CalculadoraAntiguedad.Calcular(F("2020-01-15"), F("2023-03-30"), []);
        Assert.Equal((3, 2, 2, 1), Tupla(a));
        Assert.Equal(F("2023-03-30").DayNumber - F("2020-01-15").DayNumber, a.DiasTotales);
        Assert.Equal(0, a.DiasNoComputables);
    }

    [Fact]
    public void Licencia_sin_goce_descuenta_dias()
    {
        var sin = CalculadoraAntiguedad.Calcular(F("2020-01-15"), F("2023-03-30"), []);
        // 30 dias inclusivos (2021-01-01..2021-01-30)
        var con = CalculadoraAntiguedad.Calcular(F("2020-01-15"), F("2023-03-30"), [Lic("2021-01-01", "2021-01-30")]);
        Assert.Equal(30, con.DiasNoComputables);
        Assert.Equal(sin.DiasTotales - 30, con.DiasTotales);
        // base efectiva 2020-02-14 -> 3 anios, 1 mes (2023-03-14), 16 dias = 2 semanas + 2 dias
        Assert.Equal((3, 1, 2, 2), Tupla(con));
    }

    [Fact]
    public void Antiguedad_a_fecha_de_corte_pasada()
    {
        // a una fecha anterior no entra lo posterior, ni las licencias posteriores al corte
        var lic = new[] { Lic("2022-06-01", "2022-06-30") };
        var a = CalculadoraAntiguedad.Calcular(F("2020-01-15"), F("2021-07-20"), lic);
        Assert.Equal((1, 6, 0, 5), Tupla(a));
        Assert.Equal(0, a.DiasNoComputables);
    }

    [Fact]
    public void Corte_igual_o_anterior_a_la_base_da_cero()
    {
        Assert.Equal(0, CalculadoraAntiguedad.Calcular(F("2020-01-15"), F("2020-01-15"), []).DiasTotales);
        var antes = CalculadoraAntiguedad.Calcular(F("2020-01-15"), F("2019-01-01"), [Lic("2019-01-01", null)]);
        Assert.Equal((0, 0, 0, 0, 0, 0),
            (antes.Anios, antes.Meses, antes.Semanas, antes.Dias, antes.DiasTotales, antes.DiasNoComputables));
    }

    [Fact]
    public void Bordes_de_calendario_fin_de_mes_y_bisiesto()
    {
        // 31-ene -> 28-feb: un mes completo (se usa el ultimo dia del mes destino)
        Assert.Equal((0, 1, 0, 0), Tupla(CalculadoraAntiguedad.Calcular(F("2021-01-31"), F("2021-02-28"), [])));
        // 31-ene -> 27-feb: aun no completa el mes: 27 dias = 3 semanas + 6 dias
        Assert.Equal((0, 0, 3, 6), Tupla(CalculadoraAntiguedad.Calcular(F("2021-01-31"), F("2021-02-27"), [])));
        // 29-feb-2020 -> 28-feb-2021: un anio completo; 27-feb-2021: 11 meses (hasta 29-ene) y 29 dias
        Assert.Equal((1, 0, 0, 0), Tupla(CalculadoraAntiguedad.Calcular(F("2020-02-29"), F("2021-02-28"), [])));
        Assert.Equal((0, 11, 4, 1), Tupla(CalculadoraAntiguedad.Calcular(F("2020-02-29"), F("2021-02-27"), [])));
        // sin deriva por meses cortos: 31-ene -> 31-mar son 2 meses exactos
        Assert.Equal((0, 2, 0, 0), Tupla(CalculadoraAntiguedad.Calcular(F("2021-01-31"), F("2021-03-31"), [])));
        // cruce de anio
        Assert.Equal((0, 0, 0, 2), Tupla(CalculadoraAntiguedad.Calcular(F("2020-12-30"), F("2021-01-01"), [])));
    }

    [Fact]
    public void Periodos_traslapados_no_se_cuentan_dos_veces_y_se_acotan_al_rango()
    {
        var periodos = new[]
        {
            Lic("2021-01-01", "2021-01-20"), Lic("2021-01-10", "2021-01-30"), // union = 30 dias
            Lic("2019-12-01", "2020-01-16"),                                   // solo 15 y 16 de enero de 2020 = 2
            Lic("2023-03-25", null),                                           // abierta: hasta el 29 (dia previo al corte) = 5
        };
        var a = CalculadoraAntiguedad.Calcular(F("2020-01-15"), F("2023-03-30"), periodos);
        Assert.Equal(37, a.DiasNoComputables);
        Assert.Equal(F("2023-03-30").DayNumber - F("2020-01-15").DayNumber - 37, a.DiasTotales);
    }
}
