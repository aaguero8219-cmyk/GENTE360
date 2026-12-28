using Gente360.Infraestructura.ManualPuestos;

namespace Gente360.Pruebas.Unidad;

public class GeneradorHistorialManualPuestoPdfTests
{
    [Fact]
    public void Fecha_del_pdf_se_muestra_en_hora_de_costa_rica_sin_depender_de_la_zona_del_servidor()
    {
        var utc = new DateTimeOffset(2026, 12, 2, 16, 30, 0, TimeSpan.Zero);
        Assert.Equal("02/12/2026 10:30", GeneradorHistorialManualPuestoPdf.FechaHoraCr(utc));
    }
}
