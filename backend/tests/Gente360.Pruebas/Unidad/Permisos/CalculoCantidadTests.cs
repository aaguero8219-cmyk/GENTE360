using Gente360.Dominio.Permisos;

namespace Gente360.Pruebas.Unidad.Permisos;

public class CalculoCantidadTests
{
    [Fact]
    public void HorasEntre_devuelve_decimal_de_horas()
    {
        Assert.Equal(2.5m, CalculoPermiso.HorasEntre(new TimeOnly(8, 0), new TimeOnly(10, 30)));
        Assert.Equal(0.25m, CalculoPermiso.HorasEntre(new TimeOnly(9, 0), new TimeOnly(9, 15)));
    }

    [Fact]
    public void HorasEntre_rechaza_fin_menor_o_igual_al_inicio()
    {
        Assert.Throws<ArgumentException>(() => CalculoPermiso.HorasEntre(new TimeOnly(9, 0), new TimeOnly(9, 0)));
        Assert.Throws<ArgumentException>(() => CalculoPermiso.HorasEntre(new TimeOnly(10, 0), new TimeOnly(9, 0)));
    }
}
