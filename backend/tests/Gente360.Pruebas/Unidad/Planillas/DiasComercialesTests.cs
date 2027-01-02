using Gente360.Dominio.Planillas.Motor;
using Xunit;

namespace Gente360.Pruebas.Unidad.Planillas;

public class DiasComercialesTests
{
    [Theory]
    [InlineData("2027-01-01", "2027-01-31", 30)] [InlineData("2027-02-01", "2027-02-28", 30)]
    [InlineData("2028-02-01", "2028-02-29", 30)] [InlineData("2027-01-16", "2027-01-31", 15)]
    [InlineData("2027-03-01", "2027-03-15", 15)] [InlineData("2027-01-01", "2027-01-10", 10)]
    [InlineData("2027-01-20", "2027-01-31", 11)] [InlineData("2027-02-16", "2027-02-28", 15)]
    public void Cuenta_en_mes_comercial(string d, string h, int dias) =>
        Assert.Equal(dias, DiasComerciales.Contar(DateOnly.Parse(d), DateOnly.Parse(h)));
}
