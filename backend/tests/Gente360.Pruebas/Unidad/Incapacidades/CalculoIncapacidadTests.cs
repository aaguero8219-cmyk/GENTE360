using Gente360.Dominio.Expediente.Incapacidades;

namespace Gente360.Pruebas.Unidad.Incapacidades;

public class CalculoIncapacidadTests
{
    [Fact]
    public void DiasNaturales_cuenta_inclusivo()
    {
        Assert.Equal(5, CalculoIncapacidad.DiasNaturales(new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 7)));
        Assert.Equal(1, CalculoIncapacidad.DiasNaturales(new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 3)));
    }

    [Fact]
    public void DiasNaturales_rechaza_fin_menor_al_inicio()
    {
        Assert.Throws<ArgumentException>(() => CalculoIncapacidad.DiasNaturales(new DateOnly(2026, 11, 4), new DateOnly(2026, 11, 3)));
    }
}
