using Gente360.Dominio.Catalogos;

namespace Gente360.Pruebas.Unidad;

public class UnidadAncestrosTests
{
    [Fact]
    public void Ancestros_sube_hasta_la_raiz_excluyendo_self()
    {
        var r = new Gente360.Dominio.Catalogos.Unidad { Id = 1 };
        var a = new Gente360.Dominio.Catalogos.Unidad { Id = 2, Padre = r };
        var b = new Gente360.Dominio.Catalogos.Unidad { Id = 3, Padre = a };
        var anc = b.Ancestros();
        Assert.Equal(new long[] { 2, 1 }, anc.Select(u => u.Id).ToArray());
    }

    [Fact]
    public void Ancestros_tolera_ciclos()
    {
        var x = new Gente360.Dominio.Catalogos.Unidad { Id = 1 };
        var y = new Gente360.Dominio.Catalogos.Unidad { Id = 2, Padre = x };
        x.Padre = y;
        Assert.True(x.Ancestros().Count <= 1);
    }

    [Fact]
    public void Ancestros_raiz_sin_padre_es_vacio() =>
        Assert.Empty(new Gente360.Dominio.Catalogos.Unidad { Id = 1 }.Ancestros());
}
