using ClosedXML.Excel;
using Gente360.Dominio.Reportes;

namespace Gente360.Infraestructura.Reportes;

/// <summary>Genera el Excel del reporte historico del expediente (Inc 24) con ClosedXML (sin licencia).</summary>
public sealed class GeneradorExpedienteHistoricoXls : IGeneradorExpedienteHistoricoXls
{
    private const string Formato = "dd/MM/yyyy";

    public byte[] Generar(ExpedienteHistorico d)
    {
        using var wb = new XLWorkbook();

        var p = wb.Worksheets.Add("Portada");
        p.Cell(1, 1).Value = "Reporte hist\u00f3rico del expediente";
        p.Cell(1, 1).Style.Font.Bold = true;
        p.Cell(1, 1).Style.Font.FontSize = 14;
        Par(p, 3, "Identificaci\u00f3n", d.Identificacion);
        Par(p, 4, "Nombre", d.NombreCompleto);
        Par(p, 5, "Fecha de corte", Fecha(d.Corte));
        Par(p, 6, "Tiempo total de servicio", $"{d.DuracionTotal.Anios} a\u00f1os, {d.DuracionTotal.Meses} meses, {d.DuracionTotal.Dias} d\u00edas");
        Par(p, 7, "Total disponible de vacaciones", d.TotalDisponibleVacaciones.ToString("0.##"));
        p.Column(1).AdjustToContents();
        p.Column(2).AdjustToContents();

        var n = Hoja(wb, "Nombramientos", "Puesto", "Clase", "Especialidad", "Unidad", "Jornada", "Condici\u00f3n",
            "Acci\u00f3n de personal", "Vigencia desde", "Vigencia hasta", "A\u00f1os", "Meses", "D\u00edas");
        var r = 2;
        foreach (var x in d.Nombramientos)
        {
            Fila(n, r++, x.Puesto, x.Clase, x.Especialidad, x.Unidad, x.Jornada, x.Condicion, x.NumeroAccionPersonal,
                Fecha(x.VigenciaDesde), x.VigenciaHasta is { } h ? Fecha(h) : "Vigente", x.Anios, x.Meses, x.Dias);
        }
        n.Columns().AdjustToContents();

        var i = Hoja(wb, "Incapacidades", "Tipo", "Emisora", "Fecha inicio", "Fecha fin", "D\u00edas", "Boleta", "Estado");
        r = 2;
        foreach (var x in d.Incapacidades)
            Fila(i, r++, x.Tipo, x.Emisora, Fecha(x.FechaInicio), Fecha(x.FechaFin), x.Dias, x.Boleta, x.Estado);
        i.Columns().AdjustToContents();

        var c = Hoja(wb, "Cursos reconocidos", "Tipo de atestado", "Descripci\u00f3n", "Entidad", "Fecha de reconocimiento",
            "A\u00f1o de reconocimiento", "Fecha de vencimiento", "Estado de verificaci\u00f3n");
        r = 2;
        foreach (var x in d.Cursos)
            Fila(c, r++, x.TipoAtestado, x.Descripcion, x.Entidad, x.FechaReconocimiento is { } fr ? Fecha(fr) : null,
                x.AnioReconocimiento, x.FechaVencimiento is { } fv ? Fecha(fv) : null, x.EstadoVerificacion);
        c.Columns().AdjustToContents();

        var v = Hoja(wb, "Vacaciones", "Per\u00edodo", "Inicio", "Fin", "Devengado", "Consumido", "Reintegrado", "Disponible", "Cerrado");
        r = 2;
        foreach (var x in d.Vacaciones)
            Fila(v, r++, x.AnioOrdinal, Fecha(x.FechaInicio), x.FechaFin is { } ff ? Fecha(ff) : null,
                x.Devengado, x.Consumido, x.Reintegrado, x.Disponible, x.Cerrado ? "S\u00ed" : "No");
        v.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static string Fecha(DateOnly f) => f.ToString(Formato, System.Globalization.CultureInfo.InvariantCulture);

    private static void Par(IXLWorksheet ws, int fila, string etiqueta, string valor)
    {
        ws.Cell(fila, 1).Value = etiqueta;
        ws.Cell(fila, 1).Style.Font.Bold = true;
        ws.Cell(fila, 2).Value = valor;
    }

    private static IXLWorksheet Hoja(XLWorkbook wb, string nombre, params string[] encabezados)
    {
        var ws = wb.Worksheets.Add(nombre);
        for (var k = 0; k < encabezados.Length; k++)
            ws.Cell(1, k + 1).Value = encabezados[k];
        var rango = ws.Range(1, 1, 1, encabezados.Length);
        rango.Style.Font.Bold = true;
        rango.Style.Font.FontColor = XLColor.White;
        rango.Style.Fill.BackgroundColor = XLColor.FromHtml("#1D2958");
        ws.SheetView.FreezeRows(1);
        return ws;
    }

    private static void Fila(IXLWorksheet ws, int fila, params object?[] valores)
    {
        for (var k = 0; k < valores.Length; k++)
        {
            var celda = ws.Cell(fila, k + 1);
            switch (valores[k])
            {
                case null: break;
                case string s: celda.Value = s; break;
                case int n: celda.Value = n; break;
                case decimal m: celda.Value = m; break;
                default: celda.Value = valores[k]!.ToString(); break;
            }
        }
    }
}
