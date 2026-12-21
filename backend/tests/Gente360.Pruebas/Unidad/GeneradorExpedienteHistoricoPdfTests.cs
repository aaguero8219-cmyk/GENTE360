using Gente360.Dominio.Reportes;
using Gente360.Infraestructura.Reportes;

namespace Gente360.Pruebas.Unidad;

/// <summary>El PDF de la hoja de servicios es un documento valido (magic %PDF) con y sin datos. No se parsea el contenido.</summary>
public class GeneradorExpedienteHistoricoPdfTests
{
    private static readonly byte[] MagicPdf = [0x25, 0x50, 0x44, 0x46];

    private static ExpedienteHistorico ConDatos() => new(
        "1-0234-0567", "Ana Mar\u00eda Mora Jim\u00e9nez", new DateOnly(2026, 12, 20),
        [new NombramientoHistorico("Analista de Sistemas", "Profesional 1", "Inform\u00e1tica", "UTI", "Tiempo completo",
            "Propiedad", "AP-001", new DateOnly(2018, 3, 1), null, 8, 9, 19)],
        new DuracionHistorica(8, 9, 19),
        [new IncapacidadHistorica("Enfermedad", "CCSS", new DateOnly(2024, 1, 10), new DateOnly(2024, 1, 15), 6, "B-123", "Aprobada")],
        [new CursoReconocidoHistorico("Curso", "Gesti\u00f3n de proyectos", "INA", new DateOnly(2023, 5, 1), 2023, null, "Verificado")],
        [new PeriodoVacacionesHistorico(1, new DateOnly(2019, 3, 1), new DateOnly(2020, 2, 29), 30m, 28m, 0m, 2m, true)],
        2m, true);

    private static ExpedienteHistorico Vacio() => new(
        "1-0234-0567", "Ana Mar\u00eda Mora Jim\u00e9nez", new DateOnly(2026, 12, 20),
        [], new DuracionHistorica(0, 0, 0), [], [], [], 0m, false);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Genera_pdf_valido(bool conDatos)
    {
        var pdf = new GeneradorExpedienteHistoricoPdf().Generar(conDatos ? ConDatos() : Vacio());
        Assert.True(pdf.Length > 1024);
        Assert.Equal(MagicPdf, pdf[..4]);
    }
}
