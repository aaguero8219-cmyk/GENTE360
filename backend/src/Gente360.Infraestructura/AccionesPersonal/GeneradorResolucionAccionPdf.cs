using System.Globalization;
using Gente360.Dominio.Expediente.AccionesPersonal;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gente360.Infraestructura.AccionesPersonal;

/// <summary>
/// Genera el PDF de la resolucion de una accion de personal con QuestPDF (LicenseType.Community). Es el acto
/// administrativo que la cadena firma via RUBRICA: el area de firmas queda como espacio rotulado, y RUBRICA
/// estampa los sellos encima. Acentos como \uXXXX para mantener el fuente en ASCII.
/// </summary>
public sealed class GeneradorResolucionAccionPdf : IGeneradorResolucionAccionPdf
{
    private static readonly Color Azul = Color.FromHex("#1D2958");
    private static readonly Color Dorado = Color.FromHex("#C9A84C");

    private static readonly string[] Meses =
    [
        "enero", "febrero", "marzo", "abril", "mayo", "junio",
        "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
    ];

    static GeneradorResolucionAccionPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] Generar(DatosResolucion datos)
    {
        ArgumentNullException.ThrowIfNull(datos);

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2.2f, Unit.Centimetre);
                page.DefaultTextStyle(x => x.FontSize(11).FontColor(Colors.Black).LineHeight(1.4f));

                page.Header().Element(c => Membrete(c, datos));
                page.Content().Element(c => Cuerpo(c, datos));
                page.Footer().Element(c => PiePagina(c, datos));
            });
        }).GeneratePdf();
    }

    /// <summary>
    /// Resolucion salarial de una accion de escala (Inc 38). Dos plantillas: aumento por escala y actualizacion de informacion
    /// salarial. Lleva el salario anterior y el nuevo (es el documento legal): el PDF firmado se archiva como confidencial.
    /// </summary>
    public byte[] GenerarSalarial(DatosResolucionSalarial datos)
    {
        ArgumentNullException.ThrowIfNull(datos);
        var (titulo, decision) = datos.ClaseMovimiento switch
        {
            ClaseMovimiento.AumentoEscala => ("RESOLUCI\u00d3N DE AUMENTO SALARIAL POR ESCALA",
                " resuelve aplicar el aumento salarial de la escala n\u00famero " + datos.EscalaNumero.ToString(CultureInfo.InvariantCulture) +
                " a favor de "),
            ClaseMovimiento.ActualizacionInformacion => ("RESOLUCI\u00d3N DE ACTUALIZACI\u00d3N DE INFORMACI\u00d3N SALARIAL",
                " resuelve actualizar la informaci\u00f3n salarial conforme a la escala n\u00famero " +
                datos.EscalaNumero.ToString(CultureInfo.InvariantCulture) + " de "),
            _ => throw new ArgumentOutOfRangeException(nameof(datos), datos.ClaseMovimiento, "La clase de movimiento no es salarial."),
        };

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2.2f, Unit.Centimetre);
                page.DefaultTextStyle(x => x.FontSize(11).FontColor(Colors.Black).LineHeight(1.4f));

                page.Header().Element(c => Membrete(c, datos.InstitucionNombre, titulo, datos.NumeroAccion));
                page.Content().PaddingTop(18).Column(col =>
                {
                    col.Spacing(10);
                    col.Item().Text(t =>
                    {
                        t.Justify();
                        t.Span("La Secci\u00f3n de Gesti\u00f3n Humana de " + datos.InstitucionNombre + decision);
                        t.Span(datos.PersonaNombreCompleto).Bold();
                        t.Span(":");
                    });

                    col.Item().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8).Column(d =>
                    {
                        d.Spacing(3);
                        Fila(d, "Puesto", datos.Puesto);
                        Fila(d, "Clase", datos.Clase);
                        Fila(d, "Unidad", datos.Unidad);
                        Fila(d, "Escala salarial", "N\u00famero " + datos.EscalaNumero.ToString(CultureInfo.InvariantCulture));
                        Fila(d, "Resultado", datos.ResultadoTexto);
                        Fila(d, "Rige a partir del", FechaLarga(datos.RigeDesde));
                    });

                    col.Item().Text("Detalle salarial").FontSize(12).Bold().FontColor(Azul);
                    col.Item().Table(tabla =>
                    {
                        tabla.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(2);
                            c.RelativeColumn(3);
                            c.RelativeColumn(3);
                        });
                        Celda(tabla, "", true);
                        Celda(tabla, "Anterior", true);
                        Celda(tabla, "Nuevo", true);
                        Celda(tabla, "Esquema", true);
                        Celda(tabla, datos.EsquemaAnterior, false);
                        Celda(tabla, datos.EsquemaNuevo, false);
                        Celda(tabla, "Salario", true);
                        Celda(tabla, Monto(datos.MontoAnterior), false);
                        Celda(tabla, Monto(datos.MontoNuevo), false);
                    });

                    if (!string.IsNullOrWhiteSpace(datos.Justificacion))
                        col.Item().Text(t =>
                        {
                            t.Justify();
                            t.Span("Justificaci\u00f3n: ").SemiBold();
                            t.Span(datos.Justificacion);
                        });

                    Firmas(col, datos.Firmantes);
                });
                page.Footer().Element(c => PiePagina(c, datos.InstitucionNombre, datos.NumeroAccion));
            });
        }).GeneratePdf();
    }

    private static void Celda(TableDescriptor tabla, string texto, bool encabezado)
    {
        var celda = tabla.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(4).PaddingHorizontal(6);
        if (encabezado) celda.Text(texto).SemiBold().FontColor(Azul);
        else celda.Text(texto);
    }

    private static string Monto(decimal monto) => "\u20a1" + monto.ToString("N2", CultureInfo.InvariantCulture);

    private static void Membrete(IContainer container, DatosResolucion datos) =>
        Membrete(container, datos.InstitucionNombre, "RESOLUCI\u00d3N DE ACCI\u00d3N DE PERSONAL", datos.NumeroAccion);

    private static void Membrete(IContainer container, string institucion, string titulo, string numero)
    {
        container.Column(col =>
        {
            col.Item().Text(institucion.ToUpperInvariant()).FontSize(15).Bold().FontColor(Azul);
            col.Item().Text("Secci\u00f3n de Gesti\u00f3n Humana").FontSize(10).FontColor(Colors.Grey.Darken2);
            col.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor(Dorado);
            col.Item().PaddingTop(14).AlignCenter().Text(titulo)
                .FontSize(16).Bold().FontColor(Azul);
            col.Item().AlignCenter().Text("N\u00famero " + numero).FontSize(11).SemiBold();
        });
    }

    private static void Cuerpo(IContainer container, DatosResolucion datos)
    {
        container.PaddingTop(18).Column(col =>
        {
            col.Spacing(10);

            col.Item().Text(t =>
            {
                t.Justify();
                t.Span("La Secci\u00f3n de Gesti\u00f3n Humana de " + datos.InstitucionNombre +
                       " resuelve aprobar la siguiente acci\u00f3n de personal a favor de ");
                t.Span(datos.PersonaNombreCompleto).Bold();
                t.Span(":");
            });

            col.Item().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8).Column(d =>
            {
                d.Spacing(3);
                Fila(d, "Tipo de acci\u00f3n", datos.TipoAccion);
                Fila(d, "Puesto destino", datos.PuestoDestino);
                Fila(d, "Clase destino", datos.ClaseDestino);
                Fila(d, "Unidad destino", datos.UnidadDestino);
                Fila(d, "Rige a partir del", FechaLarga(datos.FechaEfectiva));
                if (datos.VigenciaHasta is { } hasta) Fila(d, "Vigente hasta el", FechaLarga(hasta));
            });

            if (!string.IsNullOrWhiteSpace(datos.Justificacion))
            {
                col.Item().Text(t =>
                {
                    t.Justify();
                    t.Span("Justificaci\u00f3n: ").SemiBold();
                    t.Span(datos.Justificacion);
                });
            }

            Firmas(col, datos.Firmantes);
        });
    }

    private static void Firmas(ColumnDescriptor col, IReadOnlyList<FirmanteResolucion> firmantes)
    {
        col.Item().PaddingTop(10).Text("Firmas").FontSize(12).Bold().FontColor(Azul);
        col.Item().Text("Los sellos de firma digital se estampan en los espacios siguientes.")
            .FontSize(9).FontColor(Colors.Grey.Darken2);

        // Area de firmas: espacio en blanco rotulado donde RUBRICA coloca los sellos.
        foreach (var f in firmantes)
        {
            col.Item().PaddingTop(8).ShowEntire().Column(fc =>
            {
                fc.Item().Height(55);
                fc.Item().LineHorizontal(0.7f).LineColor(Colors.Grey.Darken1);
                fc.Item().Text(t =>
                {
                    t.Span(f.Nombre).SemiBold();
                    t.Span(" \u00b7 " + f.Rol).FontColor(Colors.Grey.Darken2);
                });
            });
        }
    }

    private static void Fila(ColumnDescriptor col, string etiqueta, string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return;
        col.Item().Text(t =>
        {
            t.Span(etiqueta + ": ").SemiBold();
            t.Span(valor);
        });
    }

    private static void PiePagina(IContainer container, DatosResolucion datos) =>
        PiePagina(container, datos.InstitucionNombre, datos.NumeroAccion);

    private static void PiePagina(IContainer container, string institucion, string numero)
    {
        container.Column(col =>
        {
            col.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
            col.Item().PaddingTop(4).Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                t.Span(institucion + " \u00b7 Documento generado electr\u00f3nicamente \u00b7 " + numero);
            });
        });
    }

    private static string FechaLarga(DateOnly fecha) =>
        fecha.Day.ToString(CultureInfo.InvariantCulture) + " de " + Meses[fecha.Month - 1] +
        " de " + fecha.Year.ToString(CultureInfo.InvariantCulture);
}
