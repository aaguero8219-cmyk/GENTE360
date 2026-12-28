using Gente360.Dominio.Asistencia;
using Xunit;

namespace Gente360.Pruebas.Unidad.Asistencia;

public class EvaluadorGeocercaTests
{
    private static SitioTrabajo Sitio(int radio = 100) =>
        new() { Latitud = 9.9281, Longitud = -84.0907, RadioMetros = radio };

    [Fact]
    public void PuntoEnElCentro_EstaDentro()
        => Assert.True(EvaluadorGeocerca.DentroDelSitio(9.9281, -84.0907, Sitio()));

    [Fact]
    public void PuntoARadioMasCincuenta_EstaFuera()
    {
        // 1 grado de latitud ~ 111195 m (R=6371000); desplazar radio+50 m al norte.
        var delta = 150.0 / 111195.0;
        Assert.False(EvaluadorGeocerca.DentroDelSitio(9.9281 + delta, -84.0907, Sitio(100)));
    }

    [Fact]
    public void LatitudONulos_DevuelveNull()
    {
        Assert.Null(EvaluadorGeocerca.DentroDelSitio(null, -84.0907, Sitio()));
        Assert.Null(EvaluadorGeocerca.DentroDelSitio(9.9281, null, Sitio()));
    }

    [Fact]
    public void SitioNulo_DevuelveNull()
        => Assert.Null(EvaluadorGeocerca.DentroDelSitio(9.9281, -84.0907, null));

    [Fact]
    public void Distancia_UnGradoDeLatitud_DentroDeUnPorCiento()
    {
        var d = EvaluadorGeocerca.DistanciaMetros(9.0, -84.0, 10.0, -84.0);
        Assert.InRange(d, 111195 * 0.99, 111195 * 1.01);
    }

    [Fact]
    public void Distancia_UnKilometroAlNorte_DentroDeUnPorCiento()
    {
        var d = EvaluadorGeocerca.DistanciaMetros(9.9281, -84.0907, 9.9281 + 1000.0 / 111195.0, -84.0907);
        Assert.InRange(d, 990, 1010);
    }
}
