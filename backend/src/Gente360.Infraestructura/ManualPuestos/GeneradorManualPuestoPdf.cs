using Gente360.Dominio.ManualPuestos;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gente360.Infraestructura.ManualPuestos;

/// <summary>PDF de una version del Manual de Puestos (documento a firmar con RUBRICA), QuestPDF Community. Acentos como \uXXXX.</summary>
public sealed class GeneradorManualPuestoPdf : IGeneradorManualPuestoPdf
{
    private static readonly Color Azul = Color.FromHex("#1D2958");
    private static readonly Color Dorado = Color.FromHex("#C9A84C");

    static GeneradorManualPuestoPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] Generar(ManualPuestoPdfDatos d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(9).FontColor(Colors.Black));
            page.Header().Column(col =>
            {
                col.Item().Text("INSTITUTO DE FOMENTO Y ASESOR\u00cdA MUNICIPAL").FontSize(13).Bold().FontColor(Azul);
                col.Item().Text("Manual de Puestos \u2014 Descripci\u00f3n de puesto").FontSize(15).Bold().FontColor(Azul);
                col.Item().PaddingTop(4).LineHorizontal(1.5f).LineColor(Dorado);
                col.Item().PaddingTop(4).Text($"Clase: {d.CodigoClase} - {d.NombreClase}    Versi\u00f3n: {d.Version}");
            });
            page.Content().PaddingTop(8).Column(col =>
            {
                void Campo(string titulo, string? valor)
                {
                    if (string.IsNullOrWhiteSpace(valor)) return;
                    col.Item().PaddingTop(6).Text(titulo).SemiBold().FontColor(Azul);
                    col.Item().Text(valor);
                }
                Campo("Prop\u00f3sito", d.Proposito);
                Campo("Resultados esperados", d.ResultadosEsperados);
                Campo("Impacto en la gesti\u00f3n", d.ImpactoGestion);
                Campo("Relaciones de trabajo", d.RelacionesTrabajo);
                Campo("Activos, equipo y materiales", d.ActivosEquipoMateriales);
                Campo("Independencia funcional", d.IndependenciaFuncional);
                Campo("Supervisi\u00f3n ejercida", d.SupervisionEjercida);
                Campo("Medio ambiente", d.MedioAmbiente);
                Campo("Exigencias f\u00edsicas", d.ExigenciasFisicas);
                Campo("Personal a cargo", d.PersonalACargo);
                Campo("Categor\u00eda", d.Categoria);
                Campo("Observaci\u00f3n", d.Observacion);
                foreach (var grupo in d.Items.GroupBy(i => i.Tipo))
                {
                    col.Item().PaddingTop(6).Text(grupo.Key).SemiBold().FontColor(Azul);
                    foreach (var i in grupo) col.Item().Text("\u2022 " + i.Texto);
                }
                col.Item().PaddingTop(24).Text("Firma digital de aprobaci\u00f3n: " + d.Firmante).SemiBold();
            });
            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                t.Span("P\u00e1gina "); t.CurrentPageNumber(); t.Span(" de "); t.TotalPages();
            });
        })).GeneratePdf();
    }
}
