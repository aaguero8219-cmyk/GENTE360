using Gente360.Infraestructura.Seguridad;

namespace Gente360.Pruebas.Unidad;

public class SegregacionFuncionesTests
{
    private readonly SegregacionFunciones _regla = new();

    [Fact]
    public void Mismo_actor_no_puede_registrar_y_aprobar() => Assert.True(_regla.MismoActor(7, 7));

    [Fact]
    public void Actores_distintos_pueden_registrar_y_aprobar() => Assert.False(_regla.MismoActor(7, 8));
}
