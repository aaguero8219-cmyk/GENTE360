using Gente360.Dominio.Plazas;

namespace Gente360.Pruebas.Unidad;

public class ReglasPlazaTests
{
    [Theory]
    [InlineData(TipoMovimientoPlaza.Traslado)]
    [InlineData(TipoMovimientoPlaza.Reclasificacion)]
    [InlineData(TipoMovimientoPlaza.Eliminacion)]
    public void Mover_o_eliminar_ocupada_requiere_vacante(TipoMovimientoPlaza tipo)
        => Assert.Equal(ResultadoReglaPlaza.RequiereVacante, ReglasPlaza.PuedeMover(tipo, EstadoPlaza.Activa, true));

    [Theory]
    [InlineData(TipoMovimientoPlaza.Traslado)]
    [InlineData(TipoMovimientoPlaza.Reclasificacion)]
    [InlineData(TipoMovimientoPlaza.Eliminacion)]
    public void Mover_o_eliminar_vacante_es_ok(TipoMovimientoPlaza tipo)
        => Assert.Equal(ResultadoReglaPlaza.Ok, ReglasPlaza.PuedeMover(tipo, EstadoPlaza.Activa, false));

    [Theory]
    [InlineData(TipoMovimientoPlaza.CambioPresupuesto)]
    [InlineData(TipoMovimientoPlaza.Congelamiento)]
    public void Presupuesto_o_congelar_ocupada_es_ok(TipoMovimientoPlaza tipo)
        => Assert.Equal(ResultadoReglaPlaza.Ok, ReglasPlaza.PuedeMover(tipo, EstadoPlaza.Activa, true));

    [Theory]
    [InlineData(TipoMovimientoPlaza.Creacion, false)]
    [InlineData(TipoMovimientoPlaza.Traslado, false)]
    [InlineData(TipoMovimientoPlaza.Reclasificacion, true)]
    [InlineData(TipoMovimientoPlaza.CambioPresupuesto, false)]
    [InlineData(TipoMovimientoPlaza.Congelamiento, false)]
    [InlineData(TipoMovimientoPlaza.Reactivacion, false)]
    [InlineData(TipoMovimientoPlaza.Eliminacion, true)]
    public void Cualquier_movimiento_sobre_eliminada_se_rechaza(TipoMovimientoPlaza tipo, bool ocupada)
        => Assert.Equal(ResultadoReglaPlaza.PlazaEliminada, ReglasPlaza.PuedeMover(tipo, EstadoPlaza.Eliminada, ocupada));

    [Fact]
    public void Congelar_una_congelada_es_ya_congelada()
        => Assert.Equal(ResultadoReglaPlaza.YaCongelada, ReglasPlaza.PuedeMover(TipoMovimientoPlaza.Congelamiento, EstadoPlaza.Congelada, false));

    [Fact]
    public void Reactivar_una_activa_es_no_congelada()
        => Assert.Equal(ResultadoReglaPlaza.NoCongelada, ReglasPlaza.PuedeMover(TipoMovimientoPlaza.Reactivacion, EstadoPlaza.Activa, false));

    [Fact]
    public void Reactivar_una_congelada_es_ok()
        => Assert.Equal(ResultadoReglaPlaza.Ok, ReglasPlaza.PuedeMover(TipoMovimientoPlaza.Reactivacion, EstadoPlaza.Congelada, false));
}
