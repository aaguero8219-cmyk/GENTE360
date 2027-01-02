using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;

namespace Gente360.Pruebas.Unidad.AccionesPersonal;

public class ReglasMovimientoTests
{
    private static Nombramiento Vigente(Condicion condicion = Condicion.Propiedad) => new()
    {
        Puesto = "Profesional 1", Clase = "P1", UnidadId = 10, Jornada = "Completa",
        Condicion = condicion, VigenciaDesde = new DateOnly(2025, 1, 1),
    };

    private static SolicitudAccionPersonal Destino(Action<SolicitudAccionPersonal>? ajuste = null)
    {
        var s = new SolicitudAccionPersonal
        {
            Puesto = "Profesional 1", Clase = "P1", UnidadId = 10, Jornada = "Completa",
            Condicion = Condicion.Propiedad, FechaEfectiva = new DateOnly(2026, 6, 1), PlazaIdDestino = 1,
        };
        ajuste?.Invoke(s);
        return s;
    }

    [Fact]
    public void Sin_vigente_es_error()
    {
        var (ok, error) = ReglasMovimiento.Validar(ClaseMovimiento.Traslado, Destino(), null);
        Assert.False(ok);
        Assert.Contains("vigente", error);
    }

    [Fact]
    public void Fecha_efectiva_no_posterior_al_inicio_del_vigente_es_error()
    {
        var d = Destino(s => { s.UnidadId = 11; s.FechaEfectiva = new DateOnly(2025, 1, 1); });
        var (ok, error) = ReglasMovimiento.Validar(ClaseMovimiento.Traslado, d, Vigente());
        Assert.False(ok);
        Assert.Contains("posterior", error);
    }

    [Fact]
    public void Sin_plaza_destino_es_error()
    {
        var d = Destino(s => { s.UnidadId = 11; s.PlazaIdDestino = null; });
        var (ok, error) = ReglasMovimiento.Validar(ClaseMovimiento.Traslado, d, Vigente());
        Assert.False(ok);
        Assert.Contains("plaza", error);
    }

    [Fact]
    public void Traslado_exige_unidad_distinta()
    {
        Assert.False(ReglasMovimiento.Validar(ClaseMovimiento.Traslado, Destino(), Vigente()).Ok);
        Assert.True(ReglasMovimiento.Validar(ClaseMovimiento.Traslado, Destino(s => s.UnidadId = 11), Vigente()).Ok);
    }

    [Fact]
    public void CambioJornada_exige_jornada_distinta()
    {
        Assert.False(ReglasMovimiento.Validar(ClaseMovimiento.CambioJornada, Destino(), Vigente()).Ok);
        Assert.True(ReglasMovimiento.Validar(ClaseMovimiento.CambioJornada, Destino(s => s.Jornada = "Parcial"), Vigente()).Ok);
    }

    [Fact]
    public void CambioCondicion_exige_condicion_distinta()
    {
        Assert.False(ReglasMovimiento.Validar(ClaseMovimiento.CambioCondicion, Destino(), Vigente()).Ok);
        Assert.True(ReglasMovimiento.Validar(ClaseMovimiento.CambioCondicion, Destino(s => s.Condicion = Condicion.Interino), Vigente()).Ok);
    }

    [Theory]
    [InlineData(ClaseMovimiento.Ascenso)]
    [InlineData(ClaseMovimiento.Reasignacion)]
    public void Ascenso_y_reasignacion_exigen_puesto_o_clase_distinta(ClaseMovimiento clase)
    {
        Assert.False(ReglasMovimiento.Validar(clase, Destino(), Vigente()).Ok);
        Assert.True(ReglasMovimiento.Validar(clase, Destino(s => s.Puesto = "Profesional 2"), Vigente()).Ok);
        Assert.True(ReglasMovimiento.Validar(clase, Destino(s => s.Clase = "P2"), Vigente()).Ok);
    }

    [Fact]
    public void Prorroga_exige_vigente_plazo_fijo()
    {
        var d = Destino(s => s.VigenciaHastaDestino = new DateOnly(2027, 6, 1));
        Assert.False(ReglasMovimiento.Validar(ClaseMovimiento.Prorroga, d, Vigente(Condicion.Propiedad)).Ok);
        Assert.True(ReglasMovimiento.Validar(ClaseMovimiento.Prorroga, d, Vigente(Condicion.PlazoFijo)).Ok);
    }

    [Fact]
    public void Prorroga_sin_vigencia_hasta_destino_es_error()
    {
        var (ok, error) = ReglasMovimiento.Validar(ClaseMovimiento.Prorroga, Destino(), Vigente(Condicion.PlazoFijo));
        Assert.False(ok);
        Assert.Contains("fin de vigencia", error);
    }

    [Fact]
    public void Prorroga_con_vigencia_hasta_no_posterior_a_la_fecha_efectiva_es_error()
    {
        var d = Destino(s => s.VigenciaHastaDestino = new DateOnly(2026, 6, 1)); // == FechaEfectiva
        Assert.False(ReglasMovimiento.Validar(ClaseMovimiento.Prorroga, d, Vigente(Condicion.PlazoFijo)).Ok);
    }

    [Fact]
    public void Prorroga_con_vigencia_hasta_posterior_es_valida()
    {
        var d = Destino(s => s.VigenciaHastaDestino = new DateOnly(2027, 6, 1));
        Assert.True(ReglasMovimiento.Validar(ClaseMovimiento.Prorroga, d, Vigente(Condicion.PlazoFijo)).Ok);
    }

    [Theory]
    [InlineData(ClaseMovimiento.AumentoEscala, true)]
    [InlineData(ClaseMovimiento.AumentoEscala, false)]
    [InlineData(ClaseMovimiento.ActualizacionInformacion, true)]
    [InlineData(ClaseMovimiento.ActualizacionInformacion, false)]
    public void clases_salariales_no_se_validan_como_movimiento(ClaseMovimiento clase, bool conVigente)
    {
        var (ok, error) = ReglasMovimiento.Validar(clase, Destino(s => s.UnidadId = 11), conVigente ? Vigente() : null);
        Assert.False(ok);
        Assert.Equal("Las acciones de aumento por escala y de actualizaci\u00f3n de informaci\u00f3n se generan desde la escala salarial; no se crean a mano.", error);
    }
}
