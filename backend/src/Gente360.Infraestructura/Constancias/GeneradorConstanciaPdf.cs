using System.Globalization;
using Gente360.Dominio.Constancias;
using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Gente360.Infraestructura.Constancias;

/// <summary>
/// Genera el PDF de una constancia con QuestPDF (LicenseType.Community) y un QR (QRCoder) a la pagina publica de
/// verificacion. Recibe un modelo plano ya resuelto (<see cref="DatosConstancia"/>), de modo que el dominio no
/// dependa de QuestPDF. El texto formal costarricense se arma en codigo (acentos como \uXXXX para mantener el
/// fuente en ASCII). El cuerpo cambia por <see cref="TipoConstancia"/> (seccion 5.1.5 del diseno).
/// </summary>
public sealed class GeneradorConstanciaPdf : IGeneradorConstanciaPdf
{
    // Azul y dorado institucionales (misma identidad visual de la familia IFAM).
    private static readonly Color Azul = Color.FromHex("#1D2958");
    private static readonly Color Dorado = Color.FromHex("#C9A84C");

    private static readonly string[] Meses =
    [
        "enero", "febrero", "marzo", "abril", "mayo", "junio",
        "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
    ];

    static GeneradorConstanciaPdf()
    {
        // Idempotente: asegura la licencia aunque el generador se use fuera del arranque de la API (p. ej. pruebas).
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] Generar(DatosConstancia datos, bool conQrVerificacion = true)
    {
        ArgumentNullException.ThrowIfNull(datos);
        // La constancia oficial (sin QR de GENTE360) no lleva bloque de verificacion: RUBRICA pone su propio sello/QR.
        var qr = conQrVerificacion ? GenerarQr(datos.UrlVerificacion) : null;

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2.2f, Unit.Centimetre);
                page.DefaultTextStyle(x => x.FontSize(11).FontColor(Colors.Black).LineHeight(1.4f));

                page.Header().Element(c => Membrete(c, datos));
                page.Content().Element(c => Cuerpo(c, datos, qr));
                page.Footer().Element(c => PiePagina(c, datos));
            });
        }).GeneratePdf();
    }

    private static void Membrete(IContainer container, DatosConstancia datos)
    {
        container.Column(col =>
        {
            col.Item().Text(datos.InstitucionNombre.ToUpperInvariant())
                .FontSize(15).Bold().FontColor(Azul);
            col.Item().Text("Secci\u00f3n de Gesti\u00f3n Humana").FontSize(10).FontColor(Colors.Grey.Darken2);
            col.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor(Dorado);
            col.Item().PaddingTop(14).AlignCenter().Text(Titulo(datos.Tipo))
                .FontSize(16).Bold().FontColor(Azul);
        });
    }

    private static void Cuerpo(IContainer container, DatosConstancia datos, byte[]? qr)
    {
        container.PaddingTop(18).Column(col =>
        {
            col.Spacing(12);
            col.Item().Text(text => { text.Justify(); text.Span(ParrafoCuerpo(datos)); });
            col.Item().PaddingTop(4).Text(t =>
            {
                t.Span("Se extiende la presente constancia a solicitud del interesado(a), el ");
                t.Span(FechaLarga(datos.FechaEmision)).Bold();
                t.Span(".");
            });

            // Sin QR de GENTE360 (constancia oficial): se omite el bloque de verificacion; RUBRICA aporta su sello.
            if (qr is null) return;

            // Bloque de verificacion: numero, QR y enlace/codigo publico.
            col.Item().PaddingTop(26).Row(row =>
            {
                row.RelativeItem().Column(info =>
                {
                    info.Spacing(3);
                    if (!string.IsNullOrWhiteSpace(datos.Numero))
                        info.Item().Text(t => { t.Span("N\u00famero: ").SemiBold(); t.Span(datos.Numero); });
                    info.Item().Text(t => { t.Span("C\u00f3digo de verificaci\u00f3n: ").SemiBold(); t.Span(datos.Codigo); });
                    info.Item().PaddingTop(6).Text("Verifique la autenticidad de este documento en:")
                        .FontSize(9).FontColor(Colors.Grey.Darken2);
                    info.Item().Text(datos.UrlVerificacion).FontSize(9).FontColor(Azul);
                });
                row.ConstantItem(110).Column(q =>
                {
                    q.Item().Width(110).Height(110).Image(qr).FitArea();
                    q.Item().AlignCenter().Text("Escanee para verificar").FontSize(8).FontColor(Colors.Grey.Darken1);
                });
            });
        });
    }

    private static void PiePagina(IContainer container, DatosConstancia datos)
    {
        container.Column(col =>
        {
            col.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
            col.Item().PaddingTop(4).Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                t.Span(datos.InstitucionNombre + " \u00b7 Documento generado electr\u00f3nicamente");
                if (!string.IsNullOrWhiteSpace(datos.Numero)) t.Span(" \u00b7 " + datos.Numero);
            });
        });
    }

    private static string Titulo(TipoConstancia tipo) => tipo switch
    {
        TipoConstancia.Laboral => "CONSTANCIA LABORAL",
        TipoConstancia.Salarial => "CONSTANCIA SALARIAL",
        TipoConstancia.TiempoLaborado => "CONSTANCIA DE TIEMPO LABORADO",
        _ => "CONSTANCIA",
    };

    private static string ParrafoCuerpo(DatosConstancia datos)
    {
        // "La Secci\u00f3n de Gesti\u00f3n Humana de {institucion} hace constar que {persona}, portador(a) de la
        //  identificaci\u00f3n {tipo} n\u00famero {num}, ..."
        var encabezado =
            "La Secci\u00f3n de Gesti\u00f3n Humana de " + datos.InstitucionNombre +
            " hace constar que " + datos.PersonaNombreCompleto +
            ", portador(a) de la identificaci\u00f3n " + datos.TipoIdentificacion +
            " n\u00famero " + datos.NumeroIdentificacion + ", ";

        return datos.Tipo switch
        {
            TipoConstancia.TiempoLaborado =>
                encabezado + "ha laborado para esta instituci\u00f3n un tiempo de " +
                Antiguedad(datos.AntiguedadAnios, datos.AntiguedadMeses) +
                ", contado a partir del " + FechaLarga(datos.FechaIngreso) + ".",

            TipoConstancia.Salarial =>
                encabezado + DescripcionLaboral(datos) +
                " Devenga un salario base mensual de \u20a1" + Monto(datos.SalarioBase) +
                " (salario base de la plaza, sin pluses ni anualidades).",

            _ => encabezado + DescripcionLaboral(datos),
        };
    }

    private static string DescripcionLaboral(DatosConstancia datos)
    {
        var texto = "labora para esta instituci\u00f3n desde el " + FechaLarga(datos.FechaIngreso);
        if (!string.IsNullOrWhiteSpace(datos.Puesto)) texto += ", en el puesto de " + datos.Puesto;
        if (!string.IsNullOrWhiteSpace(datos.Clase)) texto += " (clase " + datos.Clase + ")";
        if (!string.IsNullOrWhiteSpace(datos.Jornada)) texto += ", con jornada " + datos.Jornada;
        if (!string.IsNullOrWhiteSpace(datos.Condicion)) texto += ", en condici\u00f3n de " + datos.Condicion;
        if (!string.IsNullOrWhiteSpace(datos.Unidad)) texto += ", adscrito(a) a " + datos.Unidad;
        return texto + ".";
    }

    private static string Antiguedad(int? anios, int? meses)
    {
        var a = anios ?? 0;
        var m = meses ?? 0;
        var parteAnios = a + (a == 1 ? " a\u00f1o" : " a\u00f1os");
        var parteMeses = m + (m == 1 ? " mes" : " meses");
        return parteAnios + " y " + parteMeses;
    }

    private static string Monto(decimal? monto) =>
        (monto ?? 0m).ToString("N2", CultureInfo.InvariantCulture);

    private static string FechaLarga(DateOnly fecha) =>
        fecha.Day.ToString(CultureInfo.InvariantCulture) + " de " + Meses[fecha.Month - 1] +
        " de " + fecha.Year.ToString(CultureInfo.InvariantCulture);

    private static byte[] GenerarQr(string contenido)
    {
        using var generador = new QRCodeGenerator();
        using var datos = generador.CreateQrCode(contenido, QRCodeGenerator.ECCLevel.Q);
        var qr = new PngByteQRCode(datos);
        return qr.GetGraphic(20);
    }
}
