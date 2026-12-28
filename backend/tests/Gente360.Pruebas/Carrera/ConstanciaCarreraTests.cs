using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 25: constancia de puntos de carrera (snapshot, separa pre/post Ley 9635) y su verificacion publica sin montos.</summary>
public class ConstanciaCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record Emitida(long Id, string Numero, string Codigo, string Tipo);
    private record Peticion(string Tipo);

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient C)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await VacSiembra.Persona(d, inst, codigo, null, conPrograma: false);
        await using (var db = d.Admin())
        {
            var regla = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2000, 1, 1) };
            db.ReglasCarrera.Add(regla);
            await db.SaveChangesAsync();
            // Corte por defecto 2018-12-04: dos reconocimientos antes, uno despues, uno anulado (no cuenta).
            db.Reconocimientos.AddRange(
                Rec(inst, persona, regla.Id, 10m, new(2015, 1, 1), null, sinVenc: true),
                Rec(inst, persona, regla.Id, 4m, new(2017, 7, 1), new(2020, 6, 30), estado: EstadoReconocimiento.Historico),
                Rec(inst, persona, regla.Id, 6m, new(2024, 1, 1), new(2028, 12, 31)),
                Rec(inst, persona, regla.Id, 99m, new(2025, 1, 1), new(2029, 12, 31), estado: EstadoReconocimiento.Anulado));
            await db.SaveChangesAsync();
        }
        var u = await d.UsuarioPoblacion(inst, "yo@" + codigo + ".test", persona);
        return (d, inst, persona, d.Cliente(u, inst));
    }

    private static ReconocimientoCarrera Rec(long inst, long persona, long regla, decimal puntos, DateOnly rige, DateOnly? ultimo,
        EstadoReconocimiento estado = EstadoReconocimiento.Vigente, bool sinVenc = false) => new()
    {
        InstitucionId = inst, PersonaId = persona, AtestadoTipo = "GradoAcademico", AtestadoId = Random.Shared.NextInt64(1, 1_000_000), Origen = OrigenReconocimiento.Local,
        Puntos = puntos, Rige = rige, UltimoDiaPago = ultimo, SinVencimiento = sinVenc, ReglaAplicadaId = regla, ValorPuntoSnapshot = 1500m, Estado = estado,
        NormaSustento = sinVenc ? "N" : null, DocumentoSustentoId = sinVenc ? 1 : null,
    };

    [Fact]
    public async Task Constancia_separa_puntos_pre_y_post_ley9635_con_fechas()
    {
        var (d, inst, _, c) = await Entorno("cc25-split");
        var r = await c.PostAsJsonAsync("/me/constancias", new Peticion("CarreraProfesional"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var e = (await r.Content.ReadFromJsonAsync<Emitida>())!;
        Assert.Equal("CarreraProfesional", e.Tipo);

        await using var admin = d.Admin();
        var fila = await admin.ConstanciasEmitidas.AsNoTracking().SingleAsync(x => x.Id == e.Id);
        using var snap = JsonDocument.Parse(fila.ContenidoSnapshotJson);
        var raiz = snap.RootElement;
        Assert.Equal("2018-12-04", raiz.GetProperty("fechaCorteLey9635").GetString());

        var pre = raiz.GetProperty("preLey9635");
        Assert.Equal(14m, pre.GetProperty("totalPuntos").GetDecimal());
        var lineasPre = pre.GetProperty("lineas").EnumerateArray().ToList();
        Assert.Equal(2, lineasPre.Count);
        Assert.Contains(lineasPre, l => l.GetProperty("rige").GetString() == "2015-01-01" && l.GetProperty("sinVencimiento").GetBoolean());
        Assert.Contains(lineasPre, l => l.GetProperty("rige").GetString() == "2017-07-01" && l.GetProperty("ultimoDiaPago").GetString() == "2020-06-30");

        var post = raiz.GetProperty("postLey9635");
        Assert.Equal(6m, post.GetProperty("totalPuntos").GetDecimal());
        var lineaPost = Assert.Single(post.GetProperty("lineas").EnumerateArray());
        Assert.Equal("2024-01-01", lineaPost.GetProperty("rige").GetString());
        Assert.Equal("2028-12-31", lineaPost.GetProperty("ultimoDiaPago").GetString());

        // El PDF existe y es un PDF.
        var pdf = await c.GetAsync($"/me/constancias/{e.Id}/pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
        _ = inst;
    }

    [Fact]
    public async Task Verificacion_publica_confirma_validez_sin_mostrar_montos()
    {
        var (d, _, _, c) = await Entorno("cc25-pub");
        var e = (await (await c.PostAsJsonAsync("/me/constancias", new Peticion("CarreraProfesional"))).Content.ReadFromJsonAsync<Emitida>())!;

        var anon = new FabricaApi(pg.CadenaApp).CreateClient();
        var resp = await anon.GetAsync($"/publico/constancias/{e.Codigo}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var cuerpo = await resp.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(cuerpo);
        Assert.Equal("Vigente", json.RootElement.GetProperty("estado").GetString());
        Assert.Equal("CarreraProfesional", json.RootElement.GetProperty("tipo").GetString());

        // Ningun campo ni valor monetario: ni montos, ni salario, ni valor del punto (1500 x puntos = 9000/21000/...).
        foreach (var p in json.RootElement.EnumerateObject())
            Assert.DoesNotContain(p.Name, new[] { "monto", "salario", "valor", "valorPunto", "salarioBase" }, StringComparer.OrdinalIgnoreCase);
        // La huella (SHA-256 hex) puede contener esos digitos por azar: el barrido se hace sin el campo huella.
        var sinHuella = string.Join("|", json.RootElement.EnumerateObject().Where(p => !p.NameEquals("huella")).Select(p => p.Value.ToString()));
        Assert.DoesNotContain("1500", sinHuella);
        Assert.DoesNotContain("9000", sinHuella);
        Assert.DoesNotContain("21000", sinHuella);
        Assert.DoesNotContain("snapshot", cuerpo, StringComparison.OrdinalIgnoreCase);

        // Y el snapshot persistido tampoco guarda montos (ni el valor del punto).
        await using var admin = d.Admin();
        var snap = (await admin.ConstanciasEmitidas.AsNoTracking().SingleAsync(x => x.Id == e.Id)).ContenidoSnapshotJson;
        Assert.DoesNotContain("monto", snap, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("valorPunto", snap, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("1500", snap);
    }
}
