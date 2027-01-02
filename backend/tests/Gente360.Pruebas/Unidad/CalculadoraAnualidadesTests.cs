using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Anualidades;

namespace Gente360.Pruebas.Unidad;

public class CalculadoraAnualidadesTests
{
    private static readonly DateOnly Ingreso = new(2020, 3, 15);

    private static ReconocimientoAnualidad Propio(int primero, int cantidad, EstadoAnualidad estado) => new()
    { Id = 7, Origen = OrigenAnualidad.Institucion, PrimerAnio = primero, Cantidad = cantidad, Estado = estado, Resolucion = "R-1", Rige = new(2023, 1, 1) };

    [Fact]
    public void Lista_los_anios_cumplidos_y_el_que_esta_en_curso()
    {
        var a = CalculadoraAnualidades.Anios(Ingreso, new(2023, 3, 14), [], []);
        Assert.Equal(3, a.Count);
        Assert.Equal((Ingreso, new DateOnly(2021, 3, 14), SituacionAnio.SinReconocer), (a[0].Desde, a[0].Hasta!.Value, a[0].Situacion));
        Assert.Equal((new DateOnly(2022, 3, 15), new DateOnly(2023, 3, 14), SituacionAnio.EnCurso), (a[2].Desde, a[2].Hasta!.Value, a[2].Situacion));
        Assert.Equal(4, CalculadoraAnualidades.Anios(Ingreso, new(2023, 3, 15), [], []).Count);
    }

    [Fact]
    public void Una_licencia_sin_goce_retrasa_el_cumplimiento_de_ese_anio_y_los_siguientes()
    {
        var licencia = new PeriodoNoComputable { Desde = new(2021, 6, 1), Hasta = new(2021, 6, 30) };
        var a = CalculadoraAnualidades.Anios(Ingreso, new(2023, 1, 1), [licencia], []);
        Assert.Equal(new DateOnly(2021, 3, 14), a[0].Hasta);
        Assert.Equal(new DateOnly(2022, 4, 13), a[1].Hasta);
        Assert.Equal(new DateOnly(2022, 4, 14), a[2].Desde);
    }

    [Fact]
    public void Una_licencia_abierta_detiene_el_anio_en_curso_sin_fecha_prevista()
    {
        var a = CalculadoraAnualidades.Anios(Ingreso, new(2023, 1, 1), [new PeriodoNoComputable { Desde = new(2021, 6, 1) }], []);
        Assert.Equal(2, a.Count);
        Assert.Equal((SituacionAnio.EnCurso, (DateOnly?)null), (a[1].Situacion, a[1].Hasta));
    }

    [Fact]
    public void Cumplidos_coincide_con_la_lista_tambien_en_29_de_febrero()
    {
        var bisiesto = new DateOnly(2020, 2, 29);
        foreach (var corte in new DateOnly[] { new(2021, 2, 28), new(2021, 3, 1), new(2024, 2, 28), new(2024, 2, 29) })
            Assert.Equal(CalculadoraAnualidades.Cumplidos(bisiesto, corte, []), CalculadoraAnualidades.Anios(bisiesto, corte, [], []).Count - 1);
    }

    [Fact]
    public void Solo_lo_aprobado_cuenta_como_reconocido_y_lo_anulado_no_aparece()
    {
        var corte = new DateOnly(2025, 3, 15);
        SituacionAnio[] Situaciones(params ReconocimientoAnualidad[] r) =>
            CalculadoraAnualidades.Anios(Ingreso, corte, [], r).Select(x => x.Situacion).ToArray();
        Assert.Equal([SituacionAnio.Reconocida, SituacionAnio.Reconocida, SituacionAnio.PorAprobar, SituacionAnio.SinReconocer, SituacionAnio.SinReconocer, SituacionAnio.EnCurso],
            Situaciones(Propio(1, 2, EstadoAnualidad.Aprobado), Propio(3, 1, EstadoAnualidad.Registrado), Propio(4, 1, EstadoAnualidad.Anulado)));
    }

    [Theory]
    [InlineData("2015-01-01", "2017-12-31", 3)]
    [InlineData("2015-01-01", "2018-01-01", 4)]
    [InlineData("2015-01-01", "2015-01-01", 1)]
    public void El_tramo_externo_admite_los_anios_completos_mas_una_fraccion(string desde, string hasta, int maximo) =>
        Assert.Equal(maximo, CalculadoraAnualidades.MaximoTramo(DateOnly.Parse(desde), DateOnly.Parse(hasta)));
}
