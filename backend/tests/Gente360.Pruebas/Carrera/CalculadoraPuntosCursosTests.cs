using Gente360.Dominio.Carrera;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 14: motor de puntos de cursos y saldo de horas (puro, sin I/O).</summary>
public class CalculadoraPuntosCursosTests
{
    private static ReglaCarrera Aprov(decimal? tope = null) => new()
    { TipoAtestado = "Aprovechamiento", HorasPorPunto = 40m, MaxPuntosPorActividad = 5m, TopeTotalCapacitacion = tope };

    private static ReglaCarrera Partic(decimal? tope = null) => new()
    { TipoAtestado = "Participacion", HorasPorPunto = 80m, MaxPuntosPorActividad = 5m, TopeTotalCapacitacion = tope };

    [Fact]
    public void Aprovechamiento_130h_da_3_puntos_y_10h_sobrantes()
    {
        var r = CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 130m, 0m, Aprov());
        Assert.Equal(3m, r.Puntos);
        Assert.Equal(120m, r.HorasUsadas);
        Assert.Equal(10m, r.HorasSobrantes);
    }

    [Fact]
    public void Participacion_100h_da_1_punto_y_20h_sobrantes()
    {
        var r = CalculadoraPuntosCursos.Calcular(ModalidadCurso.Participacion, 100m, 0m, Partic());
        Assert.Equal(1m, r.Puntos);
        Assert.Equal(80m, r.HorasUsadas);
        Assert.Equal(20m, r.HorasSobrantes);
    }

    [Fact]
    public void Saldo_previo_se_suma_al_curso()
    {
        var r = CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 30m, 10m, Aprov());
        Assert.Equal(1m, r.Puntos);
        Assert.Equal(40m, r.HorasUsadas);
        Assert.Equal(0m, r.HorasSobrantes);
    }

    [Fact]
    public void Menos_de_una_unidad_no_da_puntos_y_todo_queda_como_saldo()
    {
        var r = CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 30m, 0m, Aprov());
        Assert.Equal(0m, r.Puntos);
        Assert.Equal(0m, r.HorasUsadas);
        Assert.Equal(30m, r.HorasSobrantes);
    }

    [Fact]
    public void Participacion_con_regla_de_aprovechamiento_lanza_para_no_mezclar_modalidades()
        => Assert.Throws<ArgumentException>(() =>
            CalculadoraPuntosCursos.Calcular(ModalidadCurso.Participacion, 100m, 0m, Aprov()));

    [Fact]
    public void Aprovechamiento_con_regla_de_participacion_tambien_lanza()
        => Assert.Throws<ArgumentException>(() =>
            CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 100m, 0m, Partic()));

    [Fact]
    public void Borde_205h_con_tope_activo_da_5_puntos_y_elimina_el_sobrante()
    {
        var r = CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 205m, 0m, Aprov(tope: 40m));
        Assert.Equal(5m, r.Puntos);
        Assert.Equal(0m, r.HorasSobrantes);
    }

    [Fact]
    public void Borde_205h_sin_tope_da_5_puntos_y_conserva_5h()
    {
        var r = CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 205m, 0m, Aprov());
        Assert.Equal(5m, r.Puntos);
        Assert.Equal(5m, r.HorasSobrantes);
    }

    [Fact]
    public void Saldo_previo_negativo_reporta_el_parametro_saldoPrevio()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
            CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 10m, -1m, Aprov()));
        Assert.Equal("saldoPrevio", ex.ParamName);
    }

    [Fact]
    public void Curso_de_mas_de_5_puntos_sin_tope_total_otorga_5_y_conserva_el_sobrante()
    {
        var r = CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 300m, 0m, Aprov(tope: null));
        Assert.Equal(5m, r.Puntos);
        Assert.Equal(200m, r.HorasUsadas);
        Assert.Equal(100m, r.HorasSobrantes);
    }

    [Fact]
    public void Curso_de_mas_de_5_puntos_con_tope_total_otorga_5_y_elimina_el_sobrante()
    {
        var r = CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 300m, 0m, Aprov(tope: 40m));
        Assert.Equal(5m, r.Puntos);
        Assert.Equal(200m, r.HorasUsadas);
        Assert.Equal(0m, r.HorasSobrantes);
    }

    [Fact]
    public void Con_tope_total_un_curso_bajo_el_maximo_conserva_su_sobrante()
    {
        var r = CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 130m, 0m, Aprov(tope: 40m));
        Assert.Equal(3m, r.Puntos);
        Assert.Equal(10m, r.HorasSobrantes);
    }

    [Fact]
    public void Regla_sin_horas_por_punto_es_invalida()
        => Assert.Throws<ArgumentException>(() =>
            CalculadoraPuntosCursos.Calcular(ModalidadCurso.Aprovechamiento, 40m, 0m, new ReglaCarrera()));
}
