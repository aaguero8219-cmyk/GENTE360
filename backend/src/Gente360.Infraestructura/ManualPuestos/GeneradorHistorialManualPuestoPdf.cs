using System.Globalization;
using Gente360.Dominio.ManualPuestos;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gente360.Infraestructura.ManualPuestos;

/// <summary>
/// PDF del historial de una version del Manual de Puestos (RQ 08-08) con QuestPDF (Community): encabezado institucional,
/// datos de la version y tabla de campos modificados (anterior / nuevo). Acentos como \uXXXX.
/// </summary>
public sealed class GeneradorHistorialManualPuestoPdf : IGeneradorHistorialManualPuestoPdf
{
    private static readonly Color Azul = Color.FromHex("#1D2958");
    private static readonly Color Dorado = Color.FromHex("#C9A84C");

    static GeneradorHistorialManualPuestoPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    /// <summary>Hora de Costa Rica (UTC-6, sin horario de verano), independiente de la zona del servidor.</summary>
    public static string FechaHoraCr(DateTimeOffset f) => f.ToOffset(TimeSpan.FromHours(-6)).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public byte[] Generar(HistorialManualPdfDatos d)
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
                col.Item().Text("Manual de Puestos \u2014 Historial de versi\u00f3n").FontSize(15).Bold().FontColor(Azul);
                col.Item().PaddingTop(4).LineHorizontal(1.5f).LineColor(Dorado);
                col.Item().PaddingTop(4).Text(t =>
                {
                    t.Span("Clase: ").SemiBold(); t.Span($"{d.CodigoClase} - {d.NombreClase}");
                    t.Span("    Versi\u00f3n: ").SemiBold(); t.Span(d.Numero.ToString(CultureInfo.InvariantCulture));
                });
                col.Item().Text(t =>
                {
                    t.Span("Modificado: ").SemiBold(); t.Span(FechaHoraCr(d.Fecha));
                    t.Span("    Modificado por: ").SemiBold(); t.Span(d.Usuario);
                    t.Span("    Acci\u00f3n: ").SemiBold(); t.Span(d.Accion);
                });
            });
            page.Content().PaddingTop(10).Column(col =>
            {
                col.Item().Text("Campos modificados").FontSize(11).Bold().FontColor(Azul);
                if (d.Cambios.Count == 0)
                {
                    col.Item().PaddingTop(4).Text("Sin registros").Italic().FontColor(Colors.Grey.Darken1);
                    return;
                }
                col.Item().PaddingTop(4).Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(2); c.RelativeColumn(4); c.RelativeColumn(4); });
                    t.Header(h =>
                    {
                        foreach (var titulo in new[] { "Campo", "Valor anterior", "Valor nuevo" })
                            h.Cell().Background(Azul).Padding(4).Text(titulo).FontColor(Colors.White).SemiBold();
                    });
                    foreach (var c in d.Cambios)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(c.Campo);
                        t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(c.ValorAnterior ?? "\u2014");
                        t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(c.ValorNuevo ?? "\u2014");
                    }
                });
            });
            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                t.Span("P\u00e1gina "); t.CurrentPageNumber(); t.Span(" de "); t.TotalPages();
            });
        })).GeneratePdf();
    }
}
