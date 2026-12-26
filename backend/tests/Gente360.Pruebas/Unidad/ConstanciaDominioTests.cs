using Gente360.Dominio.Constancias;

namespace Gente360.Pruebas.Unidad;

public class ConstanciaDominioTests
{
    [Fact]
    public void Enums_tienen_los_valores_esperados()
    {
        Assert.Equal(["Laboral", "Salarial", "TiempoLaborado", "CarreraProfesional"], Enum.GetNames<TipoConstancia>());
        Assert.Equal(["Vigente", "Anulada"], Enum.GetNames<EstadoConstancia>());
        Assert.Equal(["SinNombramientoVigente", "SinSalario", "PersonaInactiva", "TipoNoSoportado", "SinPuntosCarrera"], Enum.GetNames<MotivoFalloEmision>());
    }

    [Fact]
    public void ConstanciaEmitida_nace_vigente()
    {
        var c = new ConstanciaEmitida();
        Assert.Equal(EstadoConstancia.Vigente, c.Estado);
        Assert.Null(c.AnuladoPor);
    }

    [Fact]
    public void VerificacionConstancia_nace_vigente()
    {
        Assert.True(new VerificacionConstancia().Vigente);
    }

    [Fact]
    public void DatosConstancia_es_construible()
    {
        var d = new DatosConstancia(TipoConstancia.Salarial, "IFAM", "Ana Mora", "Cedula", "1-0000-0000",
            "Analista", "Profesional 1", "Tiempo completo", "Propietario", "TI",
            new DateOnly(2020, 1, 15), 1_000_000m, null, null, "CONST-2026-000001", "abc",
            new DateOnly(2026, 12, 3), "https://x/verificar/abc");
        Assert.Equal(1_000_000m, d.SalarioBase);
        Assert.Null(d.AntiguedadAnios);
    }

    [Fact]
    public void EmisionConstancia_lleva_constancia_o_fallo()
    {
        var e = new EmisionConstancia(null, MotivoFalloEmision.SinSalario);
        Assert.Null(e.Constancia);
        Assert.Equal(MotivoFalloEmision.SinSalario, e.Fallo);
    }
}
