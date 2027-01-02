using System.Globalization;
using ClosedXML.Excel;
using Gente360.Dominio.Reportes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gente360.Infraestructura.Reportes;

/// <summary>Historial de movimientos en Excel (hoja con todo y una hoja por tipo) y en PDF (una seccion por tipo).</summary>
public sealed class GeneradorHistorialMovimientos : IGeneradorHistorialMovimientos
{
    private static readonly Color Azul = Color.FromHex("#1D2958");
    private static readonly Color Dorado = Color.FromHex("#C9A84C");

    static GeneradorHistorialMovimientos() => QuestPDF.Settings.License = LicenseType.Community;

    private static string Fecha(DateOnly? f) => f?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "";
    private static string Num(decimal? n) => n?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";

    private static string Rango(HistorialMovimientos h) => (h.Desde, h.Hasta) switch
    {
        (null, null) => "Todo el historial",
        ({ } d, null) => $"Desde {Fecha(d)}",
        (null, { } a) => $"Hasta {Fecha(a)}",
        ({ } d, { } a) => $"Del {Fecha(d)} al {Fecha(a)}",
    };

    /// <summary>Tipos con movimientos, en el orden del enumerado.</summary>
    private static List<IGrouping<TipoMovimientoPersona, MovimientoPersona>> PorTipo(HistorialMovimientos h) =>
        h.Movimientos.GroupBy(m => m.Tipo).OrderBy(g => g.Key).ToList();

    public byte[] Xls(HistorialMovimientos h)
    {
        using var wb = new XLWorkbook();
        var p = wb.Worksheets.Add("Resumen");
        p.Cell(1, 1).Value = "Historial de movimientos";
        p.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        var datos = new (string, string)[]
        {
            ("Instituci\u00f3n", h.Institucion), ("Identificaci\u00f3n", h.Identificacion), ("Nombre", h.NombreCompleto),
            ("Per\u00edodo", Rango(h)), ("Generado el", Fecha(h.Corte)),
        };
        var r = 3;
        foreach (var (k, v) in datos)
        {
            p.Cell(r, 1).Value = k;
            p.Cell(r, 1).Style.Font.Bold = true;
            p.Cell(r++, 2).SetValue(v);
        }
        r++;
        Encabezados(p, r++, "Tipo de movimiento", "Cantidad");
        var grupos = PorTipo(h);
        foreach (var g in grupos)
        {
            p.Cell(r, 1).Value = TextoMovimiento.De(g.Key);
            p.Cell(r++, 2).Value = g.Count();
        }
        p.Cell(r, 1).Value = "Total";
        p.Cell(r, 2).Value = h.Movimientos.Count;
        p.Range(r, 1, r, 2).Style.Font.Bold = true;
        p.Columns().AdjustToContents();

        if (grupos.Count != 1) Hoja(wb, "Todos", h.Movimientos);
        foreach (var g in grupos) Hoja(wb, TextoMovimiento.De(g.Key), g);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Encabezados(IXLWorksheet h, int fila, params string[] textos)
    {
        for (var i = 0; i < textos.Length; i++) h.Cell(fila, i + 1).Value = textos[i];
        var rango = h.Range(fila, 1, fila, textos.Length);
        rango.Style.Font.SetBold().Font.SetFontColor(XLColor.White);
        rango.Style.Fill.BackgroundColor = XLColor.FromHtml("#1D2958");
    }

    private static void Hoja(XLWorkbook wb, string nombre, IEnumerable<MovimientoPersona> filas)
    {
        var h = wb.Worksheets.Add(nombre);
        Encabezados(h, 1, "Fecha", "Tipo", "Movimiento", "Detalle", "Desde", "Hasta", "Cantidad", "Unidad", "Estado", "Referencia");
        var r = 2;
        foreach (var m in filas)
        {
            PonerFecha(h.Cell(r, 1), m.Fecha);
            h.Cell(r, 2).SetValue(TextoMovimiento.De(m.Tipo));
            // SetValue con texto: un dato que empiece con "=" queda como texto, nunca como formula.
            h.Cell(r, 3).SetValue(m.Descripcion);
            h.Cell(r, 4).SetValue(m.Detalle ?? "");
            if (m.Desde is { } d) PonerFecha(h.Cell(r, 5), d);
            if (m.Hasta is { } a) PonerFecha(h.Cell(r, 6), a);
            if (m.Cantidad is { } c) h.Cell(r, 7).Value = c;
            h.Cell(r, 8).SetValue(m.Unidad ?? "");
            h.Cell(r, 9).SetValue(m.Estado);
            h.Cell(r, 10).SetValue(m.Referencia ?? "");
            r++;
        }
        h.SheetView.FreezeRows(1);
        if (r > 2) h.Range(1, 1, r - 1, 10).SetAutoFilter();
        h.Columns().AdjustToContents(1, 200, 8, 60);
    }

    private static void PonerFecha(IXLCell c, DateOnly f)
    {
        c.Value = f.ToDateTime(TimeOnly.MinValue);
        c.Style.DateFormat.Format = "dd/MM/yyyy";
    }

    public byte[] Pdf(HistorialMovimientos h) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(1.5f, Unit.Centimetre);
        page.DefaultTextStyle(x => x.FontSize(9));
        page.Header().Column(col =>
        {
            col.Item().Text(h.Institucion).FontSize(12).Bold().FontColor(Azul);
            col.Item().Text("Historial de movimientos").FontSize(15).Bold().FontColor(Azul);
            col.Item().PaddingTop(4).LineHorizontal(1.5f).LineColor(Dorado);
            col.Item().PaddingTop(4).Text(t =>
            {
                t.Span("Identificaci\u00f3n: ").SemiBold(); t.Span(h.Identificacion);
                t.Span("    Nombre: ").SemiBold(); t.Span(h.NombreCompleto);
                t.Span("    Per\u00edodo: ").SemiBold(); t.Span(Rango(h));
                t.Span("    Generado el: ").SemiBold(); t.Span(Fecha(h.Corte));
            });
        });
        page.Content().PaddingTop(10).Column(col =>
        {
            col.Spacing(12);
            var grupos = PorTipo(h);
            if (grupos.Count == 0) col.Item().Text("Sin movimientos con el filtro elegido.").Italic();
            foreach (var g in grupos) Seccion(col, g);
        });
        page.Footer().AlignCenter().Text(t =>
        {
            t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
            t.Span("P\u00e1gina "); t.CurrentPageNumber(); t.Span(" de "); t.TotalPages();
        });
    })).GeneratePdf();

    private static void Seccion(ColumnDescriptor col, IGrouping<TipoMovimientoPersona, MovimientoPersona> g)
    {
        col.Item().Column(c =>
        {
            c.Item().Text($"{TextoMovimiento.De(g.Key)} ({g.Count()})").FontSize(11).Bold().FontColor(Azul);
            c.Item().PaddingTop(3).Table(t =>
            {
                t.ColumnsDefinition(d =>
                {
                    foreach (var peso in new[] { 1.2f, 3.2f, 2.6f, 1.2f, 1.2f, 1.6f, 1.7f, 1.8f }) d.RelativeColumn(peso);
                });
                t.Header(x =>
                {
                    foreach (var texto in new[] { "Fecha", "Movimiento", "Detalle", "Desde", "Hasta", "Cantidad", "Estado", "Referencia" })
                        x.Cell().Background(Azul).Padding(3).Text(texto).FontColor(Colors.White).SemiBold();
                });
                foreach (var m in g)
                    foreach (var texto in new[] { Fecha(m.Fecha), m.Descripcion, m.Detalle, Fecha(m.Desde), Fecha(m.Hasta), $"{Num(m.Cantidad)} {m.Unidad}".Trim(), m.Estado, m.Referencia })
                        t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(3).Text(string.IsNullOrWhiteSpace(texto) ? "-" : texto);
            });
        });
    }
}
