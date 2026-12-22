using Gente360.Dominio.Plazas;
using Gente360.Dominio.Reclutamiento;
using Xunit;

namespace Gente360.Pruebas.Unidad.Reclutamiento;

public class MapeadorCatalogoReclutamientoTests
{
    private static Plaza Plaza(EstadoPlaza estado = EstadoPlaza.Activa) => new()
    {
        Numero = "P-001", Clase = "Profesional 1", Jornada = "Tiempo completo", CategoriaSalarial = "PS1", Estado = estado
    };

    [Fact]
    public void Unidad_se_mapea_con_codigo_y_nombre()
    {
        var r = MapeadorCatalogoReclutamiento.AUnidadRs(new Gente360.Dominio.Catalogos.Unidad { Codigo = "TI", Nombre = "Tecnolog\u00eda" });
        Assert.Equal(new UnidadRs("TI", "Tecnolog\u00eda"), r);
    }

    [Fact]
    public void Activa_sin_nombramiento_vigente_es_Vacante_con_ocupante_vacio()
    {
        var r = MapeadorCatalogoReclutamiento.APlazaRs(Plaza(), "TI", false, null, null);
        Assert.Equal("Vacante", r.Estado);
        Assert.Equal("", r.Ocupante);
    }

    [Fact]
    public void Activa_con_nombramiento_vigente_es_Ocupada_con_nombre()
    {
        var r = MapeadorCatalogoReclutamiento.APlazaRs(Plaza(), "TI", true, "Ana Mora", null);
        Assert.Equal("Ocupada", r.Estado);
        Assert.Equal("Ana Mora", r.Ocupante);
    }

    [Theory]
    [InlineData(EstadoPlaza.Congelada)]
    [InlineData(EstadoPlaza.Eliminada)]
    public void Congelada_o_Eliminada_es_Especial_sin_ocupante(EstadoPlaza estado)
    {
        var r = MapeadorCatalogoReclutamiento.APlazaRs(Plaza(estado), "TI", true, "Ana Mora", null);
        Assert.Equal("Especial", r.Estado);
        Assert.Null(r.Ocupante);
    }

    [Fact]
    public void Cargo_usa_nombre_de_clase_o_cae_a_Clase()
    {
        Assert.Equal("Analista de Sistemas", MapeadorCatalogoReclutamiento.APlazaRs(Plaza(), "TI", false, null, "Analista de Sistemas").Cargo);
        Assert.Equal("Profesional 1", MapeadorCatalogoReclutamiento.APlazaRs(Plaza(), "TI", false, null, null).Cargo);
    }

    [Fact]
    public void Campos_directos_codigo_unidad_jornada_banda_y_vence()
    {
        var r = MapeadorCatalogoReclutamiento.APlazaRs(Plaza(), "TI", false, null, null);
        Assert.Equal("P-001", r.Codigo);
        Assert.Equal("Profesional 1", r.Clase);
        Assert.Equal("TI", r.Unidad);
        Assert.Equal("Tiempo completo", r.Jornada);
        Assert.Equal("PS1", r.BandaSalarial);
        Assert.Null(r.Vence);
    }

    [Fact]
    public void Banda_vacia_si_no_hay_categoria()
    {
        var p = Plaza(); p.CategoriaSalarial = null;
        Assert.Equal("", MapeadorCatalogoReclutamiento.APlazaRs(p, "TI", false, null, null).BandaSalarial);
    }
}
