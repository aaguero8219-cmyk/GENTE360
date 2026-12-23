using Gente360.Dominio.Reclutamiento;
using Microsoft.Extensions.Configuration;

namespace Gente360.Pruebas.Unidad.Reclutamiento;

public class ReclutamientoOpcionesTests
{
    [Fact]
    public void Seccion_es_Reclutamiento() => Assert.Equal("Reclutamiento", ReclutamientoOpciones.Seccion);

    [Fact]
    public void Por_defecto_esta_deshabilitado_y_vacio()
    {
        var o = new ReclutamientoOpciones();
        Assert.False(o.Habilitado);
        Assert.Equal("", o.BaseUrl);
        Assert.Equal("", o.Llave);
        Assert.Equal("", o.SecretoWebhook);
        Assert.Null(o.CfAccessClientId);
        Assert.Null(o.CfAccessClientSecret);
    }

    [Fact]
    public void Bind_de_la_seccion_llena_las_propiedades()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Reclutamiento:Habilitado"] = "true",
            ["Reclutamiento:BaseUrl"] = "https://rs.example.test",
            ["Reclutamiento:Llave"] = "llave-1",
            ["Reclutamiento:SecretoWebhook"] = "secreto-1",
            ["Reclutamiento:CfAccessClientId"] = "cf-id",
            ["Reclutamiento:CfAccessClientSecret"] = "cf-secret",
        }).Build();

        var o = cfg.GetSection(ReclutamientoOpciones.Seccion).Get<ReclutamientoOpciones>()!;

        Assert.True(o.Habilitado);
        Assert.Equal("https://rs.example.test", o.BaseUrl);
        Assert.Equal("llave-1", o.Llave);
        Assert.Equal("secreto-1", o.SecretoWebhook);
        Assert.Equal("cf-id", o.CfAccessClientId);
        Assert.Equal("cf-secret", o.CfAccessClientSecret);
    }
}
