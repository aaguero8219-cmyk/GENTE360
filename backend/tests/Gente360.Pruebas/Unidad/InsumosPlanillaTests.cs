using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Insumos;

namespace Gente360.Pruebas.Unidad;

public class InsumosPlanillaTests
{
    /// <summary>IBAN ficticio con digitos de control correctos.</summary>
    public static string IbanDePrueba(long cuenta)
    {
        var cuerpo = "0999" + cuenta.ToString("D14");
        var resto = 0;
        foreach (var c in cuerpo + "122700") resto = (resto * 10 + (c - '0')) % 97;
        return "CR" + (98 - resto).ToString("D2") + cuerpo;
    }

    [Fact]
    public void Iban_valida_formato_y_digitos_de_control()
    {
        // Ejemplo publico del registro de IBAN para Costa Rica.
        Assert.True(Iban.EsValido("CR05015202001026284066"));
        Assert.True(Iban.EsValido(IbanDePrueba(12345)));
        Assert.True(Iban.EsValido(Iban.Normalizar("cr05 0152-0200 1026 2840 66")));
        foreach (var malo in new[] { "", "CR", "CR06015202001026284066", "CR0501520200102628406", "CR050152020010262840666", "ES0501520200102628406X", "CR05015202001026284O66" })
            Assert.False(Iban.EsValido(malo), malo);
    }

    [Theory]
    [InlineData(FrecuenciaPago.Mensual, 12)]
    [InlineData(FrecuenciaPago.Quincenal, 24)]
    [InlineData(FrecuenciaPago.Bisemanal, 27)]
    [InlineData(FrecuenciaPago.Semanal, 53)]
    public void El_anio_se_divide_sin_huecos_en_cada_frecuencia(FrecuenciaPago f, int esperados)
    {
        foreach (var anio in new[] { 2027, 2028 }) // 2028 es bisiesto
        {
            var t = GeneradorPeriodos.Generar(anio, f, new DateOnly(anio, 1, 1))!;
            Assert.Equal(esperados, t.Count);
            Assert.Equal(new DateOnly(anio, 1, 1), t[0].Desde);
            for (var i = 1; i < t.Count; i++) Assert.Equal(t[i - 1].Hasta.AddDays(1), t[i].Desde);
            Assert.True(t[^1].Hasta >= new DateOnly(anio, 12, 31));
        }
        if (f == FrecuenciaPago.Mensual)
            Assert.Equal(new DateOnly(2028, 2, 29), GeneradorPeriodos.Generar(2028, f, new DateOnly(2028, 1, 1))![1].Hasta);
    }

    [Fact]
    public void El_inicio_debe_calzar_con_la_frecuencia()
    {
        Assert.Null(GeneradorPeriodos.Generar(2027, FrecuenciaPago.Mensual, new DateOnly(2027, 1, 2)));
        Assert.Null(GeneradorPeriodos.Generar(2027, FrecuenciaPago.Quincenal, new DateOnly(2027, 1, 15)));
        Assert.Equal(23, GeneradorPeriodos.Generar(2027, FrecuenciaPago.Quincenal, new DateOnly(2027, 1, 16))!.Count);
        Assert.Null(GeneradorPeriodos.Generar(2027, FrecuenciaPago.Semanal, new DateOnly(2026, 12, 31)));
    }

    [Fact]
    public void Un_pago_en_fin_de_semana_pasa_al_viernes()
    {
        Assert.Equal(new DateOnly(2027, 1, 29), GeneradorPeriodos.DiaHabilAnterior(new DateOnly(2027, 1, 31))); // domingo
        Assert.Equal(new DateOnly(2027, 1, 29), GeneradorPeriodos.DiaHabilAnterior(new DateOnly(2027, 1, 30))); // sabado
        Assert.Equal(new DateOnly(2027, 1, 29), GeneradorPeriodos.DiaHabilAnterior(new DateOnly(2027, 1, 29)));
    }
}
