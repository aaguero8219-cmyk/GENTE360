using System.Globalization;
using Gente360.Dominio.Constancias;
using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gente360.Infraestructura.Constancias;

/// <summary>
/// PDF de la constancia de puntos de carrera profesional (QuestPDF Community + QR de verificacion). Muestra los puntos
/// separados en dos tablas (antes y desde el corte de la Ley 9635) con sus fechas. NO incluye montos.
/// </summary>
public sealed class GeneradorConstanciaCarreraPdf : IGeneradorConstanciaCarreraPdf
{
    private static readonly Color Azul = Color.FromHex("#1D2958");
    private static readonly Color Dorado = Color.FromHex("#C9A84C");

    static GeneradorConstanciaCarreraPdf() { QuestPDF.Settings.License = LicenseType.Community; }

    public byte[] Generar(DatosConstanciaCarrera d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var qr = GenerarQr(d.UrlVerificacion);
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2.2f, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(10).LineHeight(1.35f));
            page.Header().Column(col =>
            {
                col.Item().Text(d.InstitucionNombre.ToUpperInvariant()).FontSize(15).Bold().FontColor(Azul);
                col.Item().Text("Secci\u00f3n de Gesti\u00f3n Humana").FontSize(10).FontColor(Colors.Grey.Darken2);
                col.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor(Dorado);
                col.Item().PaddingTop(12).AlignCenter().Text("CONSTANCIA DE PUNTOS DE CARRERA PROFESIONAL").FontSize(15).Bold().FontColor(Azul);
            });
            page.Content().PaddingTop(16).Column(col =>
            {
                col.Spacing(10);
                col.Item().Text(t =>
                {
                    t.Justify();
                    t.Span("La Secci\u00f3n de Gesti\u00f3n Humana de " + d.InstitucionNombre + " hace constar que " + d.PersonaNombreCompleto +
                           ", portador(a) de la identificaci\u00f3n " + d.TipoIdentificacion + " n\u00famero " + d.NumeroIdentificacion +
                           ", tiene reconocidos los siguientes puntos de carrera profesional, separados seg\u00fan la fecha de corte de la Ley 9635 (" +
                           Fecha(d.FechaCorteLey9635) + ").");
                });
                Bloque(col, "Puntos reconocidos antes de la Ley 9635 (rige anterior al " + Fecha(d.FechaCorteLey9635) + ")", d.Pre);
                Bloque(col, "Puntos reconocidos desde la Ley 9635 (rige a partir del " + Fecha(d.FechaCorteLey9635) + ")", d.Post);
                col.Item().PaddingTop(4).Text("Se extiende la presente constancia a solicitud del interesado(a), el " + Fecha(d.FechaEmision) + ".");
                col.Item().PaddingTop(16).Row(row =>
                {
                    row.RelativeItem().Column(info =>
                    {
                        info.Spacing(3);
                        if (!string.IsNullOrWhiteSpace(d.Numero)) info.Item().Text("N\u00famero: " + d.Numero);
                        info.Item().Text("C\u00f3digo de verificaci\u00f3n: " + d.Codigo);
                        info.Item().Text("Verifique la autenticidad en: " + d.UrlVerificacion).FontSize(9).FontColor(Azul);
                    });
                    row.ConstantItem(100).Image(qr).FitArea();
                });
            });
            page.Footer().Text(d.InstitucionNombre + " \u00b7 Documento generado electr\u00f3nicamente").FontSize(8).FontColor(Colors.Grey.Darken1);
        })).GeneratePdf();
    }

    private static void Bloque(ColumnDescriptor col, string titulo, BloqueConstanciaCarrera b)
    {
        col.Item().PaddingTop(6).Text(titulo).Bold().FontColor(Azul);
        if (b.Lineas.Count == 0)
        {
            col.Item().Text("Sin puntos en este per\u00edodo.").FontColor(Colors.Grey.Darken2);
            return;
        }
        col.Item().Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(3); c.RelativeColumn(1); c.RelativeColumn(2); c.RelativeColumn(2); c.RelativeColumn(2);
            });
            t.Header(h =>
            {
                foreach (var x in new[] { "Concepto", "Puntos", "Rige desde", "Hasta", "Estado" })
                    h.Cell().Background(Colors.Grey.Lighten3).Padding(3).Text(x).Bold().FontSize(9);
            });
            foreach (var l in b.Lineas)
            {
                t.Cell().Padding(3).Text(l.Tipo);
                t.Cell().Padding(3).Text(l.Puntos.ToString("0.##", CultureInfo.InvariantCulture));
                t.Cell().Padding(3).Text(Fecha(l.Rige));
                t.Cell().Padding(3).Text(l.SinVencimiento ? "Sin vencimiento" : l.UltimoDiaPago is { } u ? Fecha(u) : "-");
                t.Cell().Padding(3).Text(l.Estado);
            }
        });
        col.Item().AlignRight().Text("Total de puntos: " + b.TotalPuntos.ToString("0.##", CultureInfo.InvariantCulture)).SemiBold();
    }

    private static string Fecha(DateOnly f) => f.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static byte[] GenerarQr(string contenido)
    {
        using var g = new QRCodeGenerator();
        using var datos = g.CreateQrCode(contenido, QRCodeGenerator.ECCLevel.Q);
        return new PngByteQRCode(datos).GetGraphic(20);
    }
}
