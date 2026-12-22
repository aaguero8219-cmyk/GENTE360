using System.Globalization;
using Gente360.Dominio.Reportes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gente360.Infraestructura.Reportes;

/// <summary>
/// Genera el PDF "Hoja de servicios" del reporte historico del expediente (Inc 24) con QuestPDF (Community).
/// Encabezado con identificacion, corte y tiempo total, y cuatro secciones en tabla. Las secciones vacias
/// muestran "Sin registros". Acentos como \uXXXX para mantener el fuente en ASCII.
/// </summary>
public sealed class GeneradorExpedienteHistoricoPdf : IGeneradorExpedienteHistoricoPdf
{
    private static readonly Color Azul = Color.FromHex("#1D2958");
    private static readonly Color Dorado = Color.FromHex("#C9A84C");

    static GeneradorExpedienteHistoricoPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] Generar(ExpedienteHistorico datos)
    {
        ArgumentNullException.ThrowIfNull(datos);

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(1.5f, Unit.Centimetre);
                page.DefaultTextStyle(x => x.FontSize(9).FontColor(Colors.Black));

                page.Header().Element(c => Encabezado(c, datos));
                page.Content().PaddingTop(10).Column(col =>
                {
                    col.Spacing(12);
                    col.Item().Element(c => Nombramientos(c, datos));
                    col.Item().Element(c => Incapacidades(c, datos));
                    col.Item().Element(c => Cursos(c, datos));
                    col.Item().Element(c => Vacaciones(c, datos));
                });
                page.Footer().AlignCenter().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                    t.Span("P\u00e1gina ");
                    t.CurrentPageNumber();
                    t.Span(" de ");
                    t.TotalPages();
                });
            });
        }).GeneratePdf();
    }

    private static void Encabezado(IContainer container, ExpedienteHistorico d)
    {
        container.Column(col =>
        {
            col.Item().Text("INSTITUTO DE FOMENTO Y ASESOR\u00cdA MUNICIPAL").FontSize(13).Bold().FontColor(Azul);
            col.Item().Text("Hoja de servicios").FontSize(15).Bold().FontColor(Azul);
            col.Item().PaddingTop(4).LineHorizontal(1.5f).LineColor(Dorado);
            col.Item().PaddingTop(4).Text(t =>
            {
                t.Span("Identificaci\u00f3n: ").SemiBold(); t.Span(d.Identificacion);
                t.Span("    Nombre: ").SemiBold(); t.Span(d.NombreCompleto);
                t.Span("    Corte: ").SemiBold(); t.Span(Fecha(d.Corte));
                t.Span("    Tiempo total: ").SemiBold(); t.Span(Duracion(d.DuracionTotal.Anios, d.DuracionTotal.Meses, d.DuracionTotal.Dias));
            });
        });
    }

    private static void Nombramientos(IContainer c, ExpedienteHistorico d) =>
        Seccion(c, "Nombramientos", d.Nombramientos.Count,
            [("Puesto", 3), ("Clase", 2), ("Especialidad", 2), ("Unidad", 2), ("Jornada", 1.3f), ("Condici\u00f3n", 1.3f),
             ("Acci\u00f3n", 1.2f), ("Desde", 1.2f), ("Hasta", 1.2f), ("Duraci\u00f3n", 1.8f)],
            tabla =>
            {
                foreach (var n in d.Nombramientos)
                {
                    Celda(tabla, n.Puesto); Celda(tabla, n.Clase); Celda(tabla, n.Especialidad); Celda(tabla, n.Unidad);
                    Celda(tabla, n.Jornada); Celda(tabla, n.Condicion); Celda(tabla, n.NumeroAccionPersonal);
                    Celda(tabla, Fecha(n.VigenciaDesde)); Celda(tabla, n.VigenciaHasta is { } h ? Fecha(h) : "Vigente");
                    Celda(tabla, Duracion(n.Anios, n.Meses, n.Dias));
                }
            });

    private static void Incapacidades(IContainer c, ExpedienteHistorico d) =>
        Seccion(c, "Incapacidades", d.Incapacidades.Count,
            [("Tipo", 2), ("Emisora", 2), ("Inicio", 1.3f), ("Fin", 1.3f), ("D\u00edas", 0.8f), ("Boleta", 1.5f), ("Estado", 1.5f)],
            tabla =>
            {
                foreach (var i in d.Incapacidades)
                {
                    Celda(tabla, i.Tipo); Celda(tabla, i.Emisora); Celda(tabla, Fecha(i.FechaInicio)); Celda(tabla, Fecha(i.FechaFin));
                    Celda(tabla, i.Dias.ToString(CultureInfo.InvariantCulture)); Celda(tabla, i.Boleta); Celda(tabla, i.Estado);
                }
            });

    private static void Cursos(IContainer c, ExpedienteHistorico d) =>
        Seccion(c, "Cursos reconocidos", d.Cursos.Count,
            [("Tipo", 1.5f), ("Descripci\u00f3n", 4), ("Entidad", 2), ("Reconocimiento", 1.6f), ("Vencimiento", 1.4f), ("Verificaci\u00f3n", 1.5f)],
            tabla =>
            {
                foreach (var k in d.Cursos)
                {
                    Celda(tabla, k.TipoAtestado); Celda(tabla, k.Descripcion); Celda(tabla, k.Entidad);
                    Celda(tabla, k.FechaReconocimiento is { } f ? Fecha(f) : k.AnioReconocimiento?.ToString(CultureInfo.InvariantCulture));
                    Celda(tabla, k.FechaVencimiento is { } v ? Fecha(v) : null); Celda(tabla, k.EstadoVerificacion);
                }
            });

    private static void Vacaciones(IContainer c, ExpedienteHistorico d) =>
        Seccion(c, "Vacaciones", d.Vacaciones.Count,
            [("Per\u00edodo", 1), ("Inicio", 1.3f), ("Fin", 1.3f), ("Devengado", 1.2f), ("Consumido", 1.2f),
             ("Reintegrado", 1.2f), ("Disponible", 1.2f), ("Estado", 1.2f)],
            tabla =>
            {
                foreach (var p in d.Vacaciones)
                {
                    Celda(tabla, p.AnioOrdinal.ToString(CultureInfo.InvariantCulture)); Celda(tabla, Fecha(p.FechaInicio));
                    Celda(tabla, p.FechaFin is { } f ? Fecha(f) : null);
                    Celda(tabla, Num(p.Devengado)); Celda(tabla, Num(p.Consumido)); Celda(tabla, Num(p.Reintegrado));
                    Celda(tabla, Num(p.Disponible)); Celda(tabla, p.Cerrado ? "Cerrado" : "Abierto");
                }
                tabla.Cell().ColumnSpan(7).AlignRight().Padding(3).Text("Total disponible").SemiBold();
                tabla.Cell().Padding(3).Text(Num(d.TotalDisponibleVacaciones)).SemiBold();
            });

    private static void Seccion(IContainer c, string titulo, int filas, (string Titulo, float Peso)[] columnas, Action<TableDescriptor> cuerpo)
    {
        c.Column(col =>
        {
            col.Item().Text(titulo).FontSize(11).Bold().FontColor(Azul);
            if (filas == 0)
            {
                col.Item().PaddingTop(2).Text("Sin registros").Italic().FontColor(Colors.Grey.Darken1);
                return;
            }
            col.Item().PaddingTop(3).Table(t =>
            {
                t.ColumnsDefinition(cd => { foreach (var (_, peso) in columnas) cd.RelativeColumn(peso); });
                t.Header(h =>
                {
                    foreach (var (nombre, _) in columnas)
                        h.Cell().Background(Azul).Padding(3).Text(nombre).FontColor(Colors.White).SemiBold();
                });
                cuerpo(t);
            });
        });
    }

    private static void Celda(TableDescriptor tabla, string? texto) =>
        tabla.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(3).Text(string.IsNullOrWhiteSpace(texto) ? "-" : texto);

    private static string Fecha(DateOnly f) => f.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Num(decimal n) => n.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Duracion(int anios, int meses, int dias) =>
        anios + " a\u00f1os, " + meses + " meses, " + dias + " d\u00edas";
}
