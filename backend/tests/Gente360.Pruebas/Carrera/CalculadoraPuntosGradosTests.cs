using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente.Atestados;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 15: motor de puntos de grados adicionales (puro, sin I/O).</summary>
public class CalculadoraPuntosGradosTests
{
    private static ReglaCarrera Regla(string tipo, decimal puntos) => new() { TipoAtestado = tipo, PuntosPorUnidad = puntos };

    [Fact]
    public void Titulo_requisito_del_puesto_da_0_con_causa()
    {
        var r = CalculadoraPuntosGrados.Calcular(NivelGrado.Maestria, null, true, Regla("Maestria", 10m));
        Assert.Equal(0m, r.Puntos);
        Assert.False(string.IsNullOrWhiteSpace(r.Causa));
        Assert.Contains("requisito", r.Causa!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Grado_adicional_no_lleva_causa()
    {
        var r = CalculadoraPuntosGrados.Calcular(NivelGrado.Maestria, null, false, Regla("Maestria", 10m));
        Assert.Equal(10m, r.Puntos);
        Assert.Null(r.Causa);
    }

    [Fact]
    public void Bachillerato_da_3() =>
        Assert.Equal(3m, CalculadoraPuntosGrados.Calcular(NivelGrado.Bachillerato, null, false, Regla("Bachillerato", 3m)).Puntos);

    [Fact]
    public void Licenciatura_derivada_da_5() =>
        Assert.Equal(5m, CalculadoraPuntosGrados.Calcular(NivelGrado.Licenciatura, OrigenLicenciatura.DerivaDelBachillerato, false, Regla("Licenciatura", 5m)).Puntos);

    [Fact]
    public void Licenciatura_independiente_da_8() =>
        Assert.Equal(8m, CalculadoraPuntosGrados.Calcular(NivelGrado.Licenciatura, OrigenLicenciatura.Independiente, false, Regla("LicenciaturaIndependiente", 8m)).Puntos);

    [Fact]
    public void Especialidad_da_7() =>
        Assert.Equal(7m, CalculadoraPuntosGrados.Calcular(NivelGrado.Especialidad, null, false, Regla("Especialidad", 7m)).Puntos);

    [Fact]
    public void Doctorado_da_12() =>
        Assert.Equal(12m, CalculadoraPuntosGrados.Calcular(NivelGrado.Doctorado, null, false, Regla("Doctorado", 12m)).Puntos);

    [Fact]
    public void Licenciatura_sin_origen_falla() =>
        Assert.Throws<ArgumentException>(() => CalculadoraPuntosGrados.Calcular(NivelGrado.Licenciatura, null, false, Regla("Licenciatura", 5m)));

    [Fact]
    public void Regla_de_otro_nivel_falla() =>
        Assert.Throws<ArgumentException>(() => CalculadoraPuntosGrados.Calcular(NivelGrado.Doctorado, null, false, Regla("Maestria", 10m)));

    [Fact]
    public void Regla_de_licenciatura_derivada_no_sirve_para_independiente() =>
        Assert.Throws<ArgumentException>(() => CalculadoraPuntosGrados.Calcular(NivelGrado.Licenciatura, OrigenLicenciatura.Independiente, false, Regla("Licenciatura", 5m)));

    [Fact]
    public void Regla_sin_puntos_falla() =>
        Assert.Throws<ArgumentException>(() => CalculadoraPuntosGrados.Calcular(NivelGrado.Doctorado, null, false, new ReglaCarrera { TipoAtestado = "Doctorado" }));

    [Fact]
    public void Requisito_da_0_aunque_la_regla_no_defina_puntos()
    {
        // Un requisito del puesto da 0 aunque la regla este incompleta; la causa manda.
        var r = CalculadoraPuntosGrados.Calcular(NivelGrado.Bachillerato, null, true, new ReglaCarrera { TipoAtestado = "Bachillerato" });
        Assert.Equal(0m, r.Puntos);
    }
}
