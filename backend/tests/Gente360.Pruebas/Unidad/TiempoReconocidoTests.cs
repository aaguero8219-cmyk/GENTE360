using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Anualidades;
using Gente360.Dominio.Vacaciones;

namespace Gente360.Pruebas.Unidad;

public class TiempoReconocidoTests
{
    private static readonly DateOnly Ingreso = new(2020, 1, 1);
    private static readonly List<TramoVacaciones> Tramos =
    [
        new() { DesdeMeses = 0, DiasHabilesPorAnio = 10 }, new() { DesdeMeses = 60, DiasHabilesPorAnio = 20 },
    ];

    private static ReconocimientoAnualidad Externo(int cantidad, DateOnly rige, EstadoAnualidad estado = EstadoAnualidad.Aprobado) =>
        new() { Origen = OrigenAnualidad.OtraInstitucion, Cantidad = cantidad, Rige = rige, Estado = estado };

    private static decimal[] Dias(DateOnly fechaBase, params ReconocimientoAnualidad[] r) =>
        MaterializadorPeriodos.Materializar(fechaBase, Tramos, CalculadoraAntiguedad.Calcular(fechaBase, new(2023, 7, 1), []),
            TiempoReconocido.Meses(fechaBase, Ingreso, r)).Select(p => p.Devengado).ToArray();

    [Fact]
    public void Cinco_anios_reconocidos_suben_los_dias_desde_el_anio_en_que_rigen()
    {
        Assert.Equal([10m, 10m, 10m, 5m], Dias(Ingreso));
        // Rige a mitad de 2022: el anio 1 y el 2 no cambian; el 3 (termina el 31-12-2022) y el que corre, si.
        Assert.Equal([10m, 10m, 20m, 10m], Dias(Ingreso, Externo(5, new(2022, 6, 1))));
    }

    [Fact]
    public void Suma_con_el_servicio_propio_para_alcanzar_el_tramo() =>
        // 3 reconocidos + 2 propios = 60 meses al iniciar el anio 3.
        Assert.Equal([10m, 10m, 20m, 10m], Dias(Ingreso, Externo(3, new(2020, 1, 1))));

    [Fact]
    public void Lo_no_aprobado_y_lo_propio_no_suman() =>
        Assert.Equal([10m, 10m, 10m, 5m], Dias(Ingreso, Externo(5, new(2020, 1, 1), EstadoAnualidad.Registrado), Externo(5, new(2020, 1, 1), EstadoAnualidad.Anulado),
            new ReconocimientoAnualidad { Origen = OrigenAnualidad.Institucion, Cantidad = 5, Rige = new(2020, 1, 1), Estado = EstadoAnualidad.Aprobado }));

    [Fact]
    public void Si_la_fecha_base_ya_incluye_ese_tiempo_no_se_cuenta_dos_veces()
    {
        var meses = TiempoReconocido.Meses(Ingreso.AddYears(-3), Ingreso, [Externo(3, new(2020, 1, 1))]);
        Assert.Equal(0, meses(new(2023, 1, 1)));
        Assert.Equal(24, TiempoReconocido.Meses(Ingreso.AddYears(-3), Ingreso, [Externo(5, new(2020, 1, 1))])(new(2023, 1, 1)));
    }
}
