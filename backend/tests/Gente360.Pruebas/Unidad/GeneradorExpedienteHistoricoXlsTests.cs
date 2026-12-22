using ClosedXML.Excel;
using Gente360.Dominio.Reportes;
using Gente360.Infraestructura.Reportes;

namespace Gente360.Pruebas.Unidad;

public class GeneradorExpedienteHistoricoXlsTests
{
    private static ExpedienteHistorico Datos(bool vacio) => new(
        "1-0000-0000", "Maria Perez Mora", new DateOnly(2026, 12, 20),
        vacio ? [] : [new NombramientoHistorico("Profesional 1", "Profesional", "TI", "UTI", "Tiempo completo", "Propiedad", "AP-001", new DateOnly(2020, 1, 1), null, 6, 11, 19)],
        new DuracionHistorica(6, 11, 19),
        vacio ? [] : [new IncapacidadHistorica("Enfermedad", "CCSS", new DateOnly(2025, 3, 1), new DateOnly(2025, 3, 5), 5, "B-1", "Aprobada")],
        vacio ? [] : [new CursoReconocidoHistorico("Curso", "Excel avanzado", "INA", new DateOnly(2024, 5, 1), 2024, null, "Verificado")],
        vacio ? [] : [new PeriodoVacacionesHistorico(1, new DateOnly(2021, 1, 1), new DateOnly(2021, 12, 31), 15m, 10m, 0m, 5m, true)],
        5m, true);

    [Fact]
    public void Genera_libro_con_portada_y_cuatro_hojas()
    {
        var bytes = new GeneradorExpedienteHistoricoXls().Generar(Datos(false));
        Assert.True(bytes.Length > 0);
        Assert.Equal(new byte[] { 0x50, 0x4B, 0x03, 0x04 }, bytes[..4]);
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        foreach (var h in new[] { "Nombramientos", "Incapacidades", "Cursos reconocidos", "Vacaciones" })
            Assert.True(wb.Worksheets.Contains(h), h);
        var portada = wb.Worksheets.First();
        Assert.Contains(portada.CellsUsed(), c => c.GetString() == "Maria Perez Mora");
        Assert.Equal("Profesional 1", wb.Worksheet("Nombramientos").Cell(2, 1).GetString());
        Assert.Equal("Enfermedad", wb.Worksheet("Incapacidades").Cell(2, 1).GetString());
        Assert.Equal("Excel avanzado", wb.Worksheet("Cursos reconocidos").Cell(2, 2).GetString());
        Assert.Equal(1, wb.Worksheet("Vacaciones").Cell(2, 1).GetValue<int>());
    }

    [Fact]
    public void Secciones_vacias_generan_solo_encabezados()
    {
        var bytes = new GeneradorExpedienteHistoricoXls().Generar(Datos(true));
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        foreach (var h in new[] { "Nombramientos", "Incapacidades", "Cursos reconocidos", "Vacaciones" })
        {
            var ws = wb.Worksheet(h);
            Assert.Equal(1, ws.LastRowUsed()!.RowNumber());
        }
    }
}
