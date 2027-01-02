using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Gente360.Infraestructura.Planillas.Rebajos;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using static Gente360.Pruebas.Planillas.RebajosApiTests;

namespace Gente360.Pruebas.Planillas;

/// <summary>Inc 35 Task 5: carga de rebajas por archivo (CSV y XLSX), errores por fila sin montos, huella y doble control del lote.</summary>
public class LoteRebajosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string Encabezado = "identificacion;concepto;forma;monto;tasa;saldo_inicial;beneficiario_nombre;beneficiario_identificacion;referencia;recibido_en;vigente_desde;vigente_hasta";

    private static string Fila(string ident, string concepto, string forma, string monto, string tasa = "", string saldo = "", string referencia = "EXP-1", string desde = "2027-01-01") =>
        $"{ident};{concepto};{forma};{monto};{tasa};{saldo};Beneficiario;1-1111-1111;{referencia};2027-01-01;{desde};";

    private static byte[] Csv(params string[] filas) => Encoding.UTF8.GetBytes(Encabezado + "\r\n" + string.Join("\r\n", filas) + "\r\n");

    private static Task<HttpResponseMessage> Subir(HttpClient c, byte[] contenido, string nombre = "lote.csv")
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(contenido), "archivo", nombre } };
        return c.PostAsync("/planillas/rebajos/lotes", form);
    }

    private static async Task<JsonElement> Lote(HttpClient c, long id) => await Json(await c.GetAsync($"/planillas/rebajos/lotes/{id}"));

    private static async Task<JsonElement> RebajosDe(HttpClient c, long persona) => await Json(await c.GetAsync($"/planillas/personas/{persona}/rebajos"));

    [Fact]
    public async Task Lote_csv_valida_filas()
    {
        var m = await Armar(pg, "lt-csv");
        var (pension, codP) = await ConceptoDe(m, "Rebajo", "PensionAlimentaria");
        var (vol, codV) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var ident = m.Cod + "-1";
        var r = await Subir(m.Calcula, Csv(
            Fila(ident, codP, "MontoFijo", "123456.78"),
            Fila(ident, codV, "Porcentaje", "", "0.10", referencia: ""),
            Fila("NO-EXISTE", codV, "MontoFijo", "5000.00"),
            Fila(ident, codV, "Triple", "5000.00")));
        var lote = await Json(r, HttpStatusCode.Created);
        Assert.Equal("Cargado", lote.GetProperty("estado").GetString());
        Assert.Equal(4, lote.GetProperty("filasLeidas").GetInt32());
        Assert.Equal(2, lote.GetProperty("filasValidas").GetInt32());
        Assert.Equal(2, lote.GetProperty("filasError").GetInt32());

        var detalle = await Lote(m.Ver, lote.GetProperty("id").GetInt64());
        var errores = detalle.GetProperty("errores").EnumerateArray().ToList();
        Assert.Equal(new[] { "persona_no_encontrada", "forma_invalida" }, errores.Select(e => e.GetProperty("mensaje").GetString()).ToArray());
        Assert.Equal(new[] { 4, 5 }, errores.Select(e => e.GetProperty("fila").GetInt32()).ToArray());
        // Los errores nunca llevan montos: solo el codigo.
        Assert.All(errores, e => Assert.Matches("^[a-z_]+$", e.GetProperty("mensaje").GetString()!));

        var rebajos = (await RebajosDe(m.Ver, m.Persona)).EnumerateArray().ToList();
        Assert.Equal(2, rebajos.Count);
        Assert.All(rebajos, x =>
        {
            Assert.Equal("Propuesto", x.GetProperty("estado").GetString());
            Assert.Equal(lote.GetProperty("id").GetInt64(), x.GetProperty("loteId").GetInt64());
        });
    }

    [Fact]
    public async Task Lote_xlsx_se_lee_igual()
    {
        var m = await Armar(pg, "lt-xlsx");
        var (vol, cod) = await ConceptoDe(m, "Rebajo", "Voluntario");
        byte[] bytes;
        using (var libro = new XLWorkbook())
        {
            var h = libro.AddWorksheet("Rebajas");
            var enc = Encabezado.Split(';');
            for (var i = 0; i < enc.Length; i++) h.Cell(1, i + 1).Value = enc[i];
            h.Cell(2, 1).Value = m.Cod + "-1"; h.Cell(2, 2).Value = cod; h.Cell(2, 3).Value = "MontoFijo"; h.Cell(2, 4).Value = 2500.5m;
            h.Cell(2, 7).Value = "Cooperativa"; h.Cell(2, 8).Value = "3-101-1"; h.Cell(2, 10).Value = new DateTime(2027, 1, 1);
            h.Cell(2, 11).Value = new DateTime(2027, 1, 1);
            using var ms = new MemoryStream();
            libro.SaveAs(ms);
            bytes = ms.ToArray();
        }
        var lote = await Json(await Subir(m.Calcula, bytes, "lote.xlsx"), HttpStatusCode.Created);
        Assert.Equal(1, lote.GetProperty("filasValidas").GetInt32());
        Assert.Equal("2500.50", (await RebajosDe(m.Ver, m.Persona)).EnumerateArray().Single().GetProperty("monto").GetString());
    }

    [Fact]
    public async Task Lote_con_concepto_sin_version_aprobada_da_error_de_fila()
    {
        var m = await Armar(pg, "lt-ver");
        var (_, sin) = await ConceptoDe(m, "Rebajo", "Voluntario", aprobar: false);
        var lote = await Json(await Subir(m.Calcula, Csv(Fila(m.Cod + "-1", sin, "MontoFijo", "1000.00"))), HttpStatusCode.Created);
        Assert.Equal(0, lote.GetProperty("filasValidas").GetInt32());
        var e = (await Lote(m.Ver, lote.GetProperty("id").GetInt64())).GetProperty("errores").EnumerateArray().Single();
        Assert.Equal("concepto_sin_version_aprobada", e.GetProperty("mensaje").GetString());
    }

    [Fact]
    public async Task Saldo_con_monto_fijo_se_acepta_y_csv_windows_1252()
    {
        var m = await Armar(pg, "lt-1252");
        var (_, cod) = await ConceptoDe(m, "Rebajo", "Voluntario");
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var fila = $"{m.Cod}-1;{cod};MontoFijo;1000.00;;5000.00;Pensi\u00f3n Se\u00f1ora;1-1;;2027-01-01;2027-01-01;";
        var bytes = System.Text.Encoding.GetEncoding(1252).GetBytes(Encabezado + "\r\n" + fila + "\r\n");
        var lote = await Json(await Subir(m.Calcula, bytes), HttpStatusCode.Created);
        Assert.Equal(1, lote.GetProperty("filasValidas").GetInt32());
        var x = (await RebajosDe(m.Ver, m.Persona)).EnumerateArray().Single();
        Assert.Equal("Pensi\u00f3n Se\u00f1ora", x.GetProperty("beneficiarioNombre").GetString());
        Assert.Equal("5000.00", x.GetProperty("saldoInicial").GetString());
    }

    [Fact]
    public async Task Xlsx_danado_o_fuera_de_rango_nunca_da_500()
    {
        var m = await Armar(pg, "lt-xbad");
        var (_, cod) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var azar = new byte[2000];
        new Random(7).NextBytes(azar);
        Assert.Equal(HttpStatusCode.BadRequest, (await Subir(m.Calcula, azar, "a.xlsx")).StatusCode);
        byte[] zip;
        using (var ms = new MemoryStream())
        {
            using (var z = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                using (var w = new StreamWriter(z.CreateEntry("hola.txt").Open())) w.Write("no soy office");
            zip = ms.ToArray();
        }
        var r = await Subir(m.Calcula, zip, "b.xlsx");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("archivo_ilegible", await r.Content.ReadAsStringAsync());

        byte[] bytes;
        using (var libro = new XLWorkbook())
        {
            var h = libro.AddWorksheet("Rebajas");
            var enc = Encabezado.Split(';');
            for (var i = 0; i < enc.Length; i++) h.Cell(1, i + 1).Value = enc[i];
            h.Cell(2, 1).Value = m.Cod + "-1"; h.Cell(2, 2).Value = cod; h.Cell(2, 3).Value = "MontoFijo"; h.Cell(2, 4).Value = 1E+30;
            h.Cell(2, 7).Value = "X"; h.Cell(2, 8).Value = "1"; h.Cell(2, 10).Value = new DateTime(2027, 1, 1); h.Cell(2, 11).Value = new DateTime(2027, 1, 1);
            using var ms = new MemoryStream();
            libro.SaveAs(ms);
            bytes = ms.ToArray();
        }
        var lote = await Json(await Subir(m.Calcula, bytes, "c.xlsx"), HttpStatusCode.Created);
        Assert.Equal(0, lote.GetProperty("filasValidas").GetInt32());
        Assert.Equal("monto_invalido", (await Lote(m.Ver, lote.GetProperty("id").GetInt64())).GetProperty("errores")[0].GetProperty("mensaje").GetString());
    }

    [Fact]
    public async Task Fila_identica_es_duplicada()
    {
        var m = await Armar(pg, "lt-dup");
        var (_, cod) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var ident = m.Cod + "-1";
        var lote = await Json(await Subir(m.Calcula, Csv(
            Fila(ident, cod, "MontoFijo", "1000.00"), Fila(ident, cod, "MontoFijo", "1000.00"),
            Fila(ident, cod, "MontoFijo", "2000.00"))), HttpStatusCode.Created);
        Assert.Equal(2, lote.GetProperty("filasValidas").GetInt32());
        var errores = (await Lote(m.Ver, lote.GetProperty("id").GetInt64())).GetProperty("errores").EnumerateArray().ToList();
        var e = Assert.Single(errores);
        Assert.Equal("fila_duplicada", e.GetProperty("mensaje").GetString());
        Assert.Equal(3, e.GetProperty("fila").GetInt32());
    }

    [Fact]
    public async Task Aprobar_lote_aprueba_sus_rebajas()
    {
        var m = await Armar(pg, "lt-ap");
        var (_, cod) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var ident = m.Cod + "-1";
        var lote = await Json(await Subir(m.Calcula, Csv(Fila(ident, cod, "MontoFijo", "1000.00"), Fila(ident, cod, "MontoFijo", "2000.00"))), HttpStatusCode.Created);
        var id = lote.GetProperty("id").GetInt64();

        // Quien cargo no lo aprueba, aunque tambien revise.
        var propio = await Json(await Subir(m.Revisa, Csv(Fila(ident, cod, "MontoFijo", "3000.00"))), HttpStatusCode.Created);
        var r = await m.Revisa.PostAsync($"/planillas/revision/rebajos/lotes/{propio.GetProperty("id").GetInt64()}/aprobar", null);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("misma_persona", await r.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Calcula.PostAsync($"/planillas/revision/rebajos/lotes/{id}/aprobar", null)).StatusCode);

        // Aparece en la bandeja como una sola fila.
        var bandeja = (await Json(await m.Revisa.GetAsync("/planillas/revision"))).EnumerateArray().Where(x => x.GetProperty("tipo").GetString() == "lote_rebajos").ToList();
        Assert.Contains(bandeja, x => x.GetProperty("id").GetInt64() == id);

        Assert.Equal(HttpStatusCode.NoContent, (await m.Revisa.PostAsync($"/planillas/revision/rebajos/lotes/{id}/aprobar", null)).StatusCode);
        var rebajos = (await RebajosDe(m.Ver, m.Persona)).EnumerateArray().Where(x => x.GetProperty("loteId").GetInt64() == id).ToList();
        Assert.Equal(2, rebajos.Count);
        Assert.All(rebajos, x => Assert.Equal("Aprobado", x.GetProperty("estado").GetString()));
        Assert.Equal("Aprobado", (await Lote(m.Ver, id)).GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await m.Revisa.PostAsync($"/planillas/revision/rebajos/lotes/{id}/aprobar", null)).StatusCode);
    }

    [Fact]
    public async Task Lote_con_filas_de_quien_revisa_no_lo_resuelve_el()
    {
        var m = await Armar(pg, "lt-propio");
        var (_, cod) = await ConceptoDe(m, "Rebajo", "Voluntario");
        // La persona ligada a quien revisa es la -3.
        var lote = await Json(await Subir(m.Calcula, Csv(Fila(m.Cod + "-3", cod, "MontoFijo", "1000.00"))), HttpStatusCode.Created);
        var r = await m.Revisa.PostAsync($"/planillas/revision/rebajos/lotes/{lote.GetProperty("id").GetInt64()}/aprobar", null);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("datos_propios", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Mismo_archivo_dos_veces()
    {
        var m = await Armar(pg, "lt-rep");
        var (_, cod) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var archivo = Csv(Fila(m.Cod + "-1", cod, "MontoFijo", "1000.00"));
        var primero = await Json(await Subir(m.Calcula, archivo), HttpStatusCode.Created);
        var otra = await Subir(m.Calcula, archivo, "otro-nombre.csv");
        Assert.Equal(HttpStatusCode.Conflict, otra.StatusCode);
        Assert.Contains("lote_repetido", await otra.Content.ReadAsStringAsync());

        var id = primero.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Revisa.PostAsJsonAsync($"/planillas/revision/rebajos/lotes/{id}/rechazar", new { motivo = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await m.Revisa.PostAsJsonAsync($"/planillas/revision/rebajos/lotes/{id}/rechazar", new { motivo = "Datos incorrectos" })).StatusCode);
        Assert.All((await RebajosDe(m.Ver, m.Persona)).EnumerateArray(), x => Assert.Equal("Rechazado", x.GetProperty("estado").GetString()));
        Assert.Equal(HttpStatusCode.Created, (await Subir(m.Calcula, archivo)).StatusCode);
    }

    [Fact]
    public async Task Limites_formato_y_plantilla()
    {
        var m = await Armar(pg, "lt-lim");
        var (_, cod) = await ConceptoDe(m, "Rebajo", "Voluntario");
        // 5.001 filas
        var filas = Enumerable.Range(0, 5001).Select(i => Fila(m.Cod + "-1", cod, "MontoFijo", $"{1000 + i}.00")).ToArray();
        var grande = await Subir(m.Calcula, Csv(filas));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, grande.StatusCode);
        Assert.Contains("archivo_muy_grande", await grande.Content.ReadAsStringAsync());
        // mas de 5 MB
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Subir(m.Calcula, new byte[5 * 1024 * 1024 + 10])).StatusCode);
        // encabezados y formato
        Assert.Equal(HttpStatusCode.BadRequest, (await Subir(m.Calcula, Encoding.UTF8.GetBytes("a;b\r\n1;2\r\n"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Subir(m.Calcula, Csv(Fila("x", cod, "MontoFijo", "1.00")), "lote.pdf")).StatusCode);
        // sin calcular no carga
        Assert.Equal(HttpStatusCode.Forbidden, (await Subir(m.Ver, Csv(Fila("x", cod, "MontoFijo", "1.00")))).StatusCode);

        var plantilla = await m.Ver.GetAsync("/planillas/rebajos/plantilla");
        Assert.Equal(HttpStatusCode.OK, plantilla.StatusCode);
        Assert.Equal(Encabezado, (await plantilla.Content.ReadAsStringAsync()).TrimStart('\uFEFF').Trim());
    }

    [Fact]
    public async Task Detalle_del_lote_lista_sus_rebajas_para_quien_revisa()
    {
        var m = await Armar(pg, "lt-det");
        var otro = await Armar(pg, "lt-det2");
        var (pension, codP) = await ConceptoDe(m, "Rebajo", "PensionAlimentaria");
        var (vol, codV) = await ConceptoDe(m, "Rebajo", "Voluntario");
        var ident = m.Cod + "-1";
        var lote = await Json(await Subir(m.Calcula, Csv(
            Fila(ident, codP, "MontoFijo", "123456.78"),
            Fila(ident, codV, "Porcentaje", "", "0.10", referencia: ""),
            Fila("NO-EXISTE", codV, "MontoFijo", "5000.00"))), HttpStatusCode.Created);
        var id = lote.GetProperty("id").GetInt64();

        // Quien revisa (y cualquiera con planilla.ver) ve a quien, cuanto y a que beneficiario.
        var filas = (await Json(await m.Revisa.GetAsync($"/planillas/rebajos/lotes/{id}/rebajos"))).EnumerateArray().ToList();
        Assert.Equal(2, filas.Count);
        Assert.All(filas, x =>
        {
            Assert.Equal(m.Persona, x.GetProperty("personaId").GetInt64());
            Assert.Equal(ident, x.GetProperty("personaIdentificacion").GetString());
            Assert.False(string.IsNullOrEmpty(x.GetProperty("persona").GetString()));
            Assert.Equal("Beneficiario", x.GetProperty("beneficiarioNombre").GetString());
            Assert.Equal("1-1111-1111", x.GetProperty("beneficiarioIdentificacion").GetString());
            Assert.Equal("2027-01-01", x.GetProperty("vigenteDesde").GetString());
            Assert.Equal(id, x.GetProperty("loteId").GetInt64());
        });
        var pen = filas.Single(x => x.GetProperty("codigoConcepto").GetString() == codP);
        Assert.Equal("123456.78", pen.GetProperty("monto").GetString());
        Assert.Equal("EXP-1", pen.GetProperty("referencia").GetString());
        Assert.Equal("PensionAlimentaria", pen.GetProperty("clase").GetString());
        var por = filas.Single(x => x.GetProperty("codigoConcepto").GetString() == codV);
        Assert.Equal("Porcentaje", por.GetProperty("forma").GetString());
        Assert.Equal("0.1", por.GetProperty("tasa").GetString());
        Assert.Equal(2, (await Json(await m.Ver.GetAsync($"/planillas/rebajos/lotes/{id}/rebajos"))).GetArrayLength());

        // Sin planilla.ver no se ve; otra institucion no lo encuentra; un lote inexistente da 404.
        Assert.Equal(HttpStatusCode.Forbidden, (await m.SoloCalcular.GetAsync($"/planillas/rebajos/lotes/{id}/rebajos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.Ver.GetAsync($"/planillas/rebajos/lotes/{id}/rebajos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.Revisa.GetAsync($"/planillas/rebajos/lotes/{id}/rebajos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.Ver.GetAsync("/planillas/rebajos/lotes/999999999/rebajos")).StatusCode);
    }
}
