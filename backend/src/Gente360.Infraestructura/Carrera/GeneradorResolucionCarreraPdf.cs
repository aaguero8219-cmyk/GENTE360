using System.Globalization;
using Gente360.Dominio.Carrera;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gente360.Infraestructura.Carrera;

/// <summary>
/// PDF de la resolucion de carrera profesional (acto administrativo que se firma con RUBRICA), QuestPDF Community. Detalla por atestado:
/// atestado, puntos, norma, rige y ultimo dia de pago (HU-CAR-13: cada reconocimiento conserva su propio plazo). Acentos como \uXXXX.
/// <see cref="Filas"/> y <see cref="Encabezados"/> son la fuente unica del texto de la tabla (el PDF y las pruebas leen lo mismo).
/// </summary>
public sealed class GeneradorResolucionCarreraPdf : IGeneradorResolucionCarreraPdf
{
    private static readonly Color Azul = Color.FromHex("#1D2958");
    private static readonly Color Dorado = Color.FromHex("#C9A84C");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Plazo para recurrir la resolucion (dias habiles); se informa al pie.</summary>
    public const int DiasHabilesRecurso = CalculadoraFechasCarrera.DiasHabilesRecurso;

    static GeneradorResolucionCarreraPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static IReadOnlyList<string> Encabezados { get; } = ["Atestado", "Puntos", "Norma", "Rige", "\u00daltimo d\u00eda de pago"];

    /// <summary>Celdas de un renglon en el orden de <see cref="Encabezados"/>.</summary>
    public static IReadOnlyList<string> Celdas(LineaResolucionPdf l) =>
        [l.Atestado, l.Puntos.ToString("0.##", Inv), l.Norma, Fecha(l.Rige), Fecha(l.UltimoDiaPago)];

    /// <summary>Texto plano de cada renglon (celdas separadas por " | ").</summary>
    public static IReadOnlyList<string> Filas(ResolucionCarreraPdfDatos d) =>
        d.Lineas.Select(l => string.Join(" | ", Celdas(l))).ToList();

    private static string Fecha(DateOnly f) => f.ToString("dd/MM/yyyy", Inv);

    public byte[] Generar(ResolucionCarreraPdfDatos d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var total = d.Lineas.Sum(l => l.Puntos);
        var monto = total * d.ValorPunto * d.Proporcion;
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.5f, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(9).FontColor(Colors.Black));
            page.Header().Column(col =>
            {
                col.Item().Text(d.Institucion.ToUpperInvariant()).FontSize(13).Bold().FontColor(Azul);
                col.Item().Text("Resoluci\u00f3n de carrera profesional").FontSize(15).Bold().FontColor(Azul);
                col.Item().PaddingTop(4).LineHorizontal(1.5f).LineColor(Dorado);
                col.Item().PaddingTop(4).Text($"Solicitud: {d.Numero}    Fecha de la resoluci\u00f3n: {Fecha(d.Fecha)}");
            });
            page.Content().PaddingTop(8).Column(col =>
            {
                col.Item().Text($"Persona funcionaria: {d.Persona}    Identificaci\u00f3n: {d.Cedula}");
                col.Item().Text($"Tipo de solicitud: {d.TipoSolicitud}    Fecha de recibo: {Fecha(d.FechaRecibo)}");
                col.Item().PaddingTop(8).Text("RESULTANDO").SemiBold().FontColor(Azul);
                col.Item().Text("Que la persona funcionaria present\u00f3 la solicitud de reconocimiento de puntos de carrera profesional con los atestados que se detallan, " +
                                "los cuales fueron estudiados y cumplen los requisitos del puesto, del esquema salarial y de la evaluaci\u00f3n del desempe\u00f1o.");
                col.Item().PaddingTop(8).Text("POR TANTO, SE RESUELVE").SemiBold().FontColor(Azul);
                col.Item().Text("Reconocer los siguientes puntos, cada uno con su propia fecha de rige y su \u00faltimo d\u00eda de pago:");
                col.Item().PaddingTop(6).Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(4); c.RelativeColumn(1); c.RelativeColumn(3); c.RelativeColumn(2); c.RelativeColumn(2);
                    });
                    t.Header(h =>
                    {
                        foreach (var e in Encabezados)
                            h.Cell().Background(Azul).Padding(3).Text(e).FontColor(Colors.White).SemiBold();
                    });
                    foreach (var l in d.Lineas)
                        foreach (var celda in Celdas(l))
                            t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(3).Text(celda);
                });
                col.Item().PaddingTop(8).Text($"Total de puntos reconocidos: {total.ToString("0.##", Inv)}").SemiBold();
                col.Item().Text($"Valor del punto: \u20a1{d.ValorPunto.ToString("N2", Inv)}    Proporci\u00f3n de jornada: {d.Proporcion.ToString("0.####", Inv)}    " +
                                $"Monto mensual de referencia: \u20a1{monto.ToString("N2", Inv)}");
                col.Item().PaddingTop(8).Text($"Contra esta resoluci\u00f3n cabe recurso dentro de {DiasHabilesRecurso} d\u00edas h\u00e1biles posteriores a su notificaci\u00f3n.");
                col.Item().PaddingTop(24).Text("Resuelve: " + d.Resolutor).SemiBold();
            });
            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                t.Span("P\u00e1gina "); t.CurrentPageNumber(); t.Span(" de "); t.TotalPages();
            });
        })).GeneratePdf();
    }
}
