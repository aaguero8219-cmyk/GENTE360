using System.Net;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Integracion;

/// <summary>Endpoints /reportes/*.csv: gate reportes.ver, BOM + encabezados, citado RFC 4180 y no-fuga entre instituciones.</summary>
public class ReportesCsvTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2031, 7, 4);

    private sealed class RelojFijo(DateOnly hoy) : IReloj
    {
        public DateOnly HoyCR() => hoy;
    }

    private sealed record Mundo(HttpClient CA, HttpClient SinPermiso);

    private static readonly string[] Rutas =
        ["/reportes/dotacion.csv", "/reportes/vacaciones.csv", "/reportes/permisos.csv", "/reportes/incapacidades.csv", "/reportes/atestados.csv"];

    private static async Task SembrarPersona(DatosTenant d, long inst, string id, string nombre)
    {
        await using var db = d.Admin();
        db.Personas.Add(new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = id,
            Nombre = nombre, PrimerApellido = "Mora", SegundoApellido = "Rojas", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<Mundo> Armar(string tag)
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rep-c-a-" + tag);
        var b = await d.Institucion("rep-c-b-" + tag);
        await SembrarPersona(d, a, "rca" + tag + "-1", "Ana, Jr");
        await SembrarPersona(d, a, "rca" + tag + "-2", "Luis \"Lucho\"");
        await SembrarPersona(d, b, "rcb" + tag + "-1", "Zoila");
        var actor = await d.UsuarioPoblacion(a, "rh@rep-c-a-" + tag + ".test", null, ("reportes", "ver"));
        var sin = await d.UsuarioPoblacion(a, "sin@rep-c-a-" + tag + ".test", null, ("personas", "ver.todas"));
        return new Mundo(Cliente(actor, a), Cliente(sin, a));
    }

    private HttpClient Cliente(long usuario, long inst)
    {
        var f = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton<IReloj>(new RelojFijo(Hoy))));
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    [Fact]
    public async Task Dotacion_csv_responde_200_text_csv_con_BOM_encabezados_y_filas()
    {
        var m = await Armar("ok");
        var r = await m.CA.GetAsync("/reportes/dotacion.csv");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("text/csv", r.Content.Headers.ContentType!.ToString());
        Assert.Contains("attachment", r.Content.Headers.ContentDisposition!.ToString());
        Assert.Contains(".csv", r.Content.Headers.ContentDisposition!.ToString());

        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var texto = System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var lineas = texto.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("Identificacion,Nombre,Unidad,Estado,Condicion,Fecha ingreso,", lineas[0]);
        Assert.Contains("rcaok-1", texto);
        Assert.True(lineas.Length >= 3);
    }

    [Fact]
    public async Task Sin_reportes_ver_los_cinco_csv_responden_403()
    {
        var m = await Armar("403");
        foreach (var ruta in Rutas)
            Assert.Equal(HttpStatusCode.Forbidden, (await m.SinPermiso.GetAsync(ruta)).StatusCode);
    }

    [Fact]
    public async Task Un_nombre_con_coma_o_comilla_sale_citado()
    {
        var m = await Armar("cita");
        var texto = await (await m.CA.GetAsync("/reportes/dotacion.csv")).Content.ReadAsStringAsync();
        Assert.Contains("\"Ana, Jr", texto);
        Assert.Contains("\"Luis \"\"Lucho\"\"", texto);
    }

    [Fact]
    public async Task Todos_los_csv_con_permiso_responden_200_con_BOM()
    {
        var m = await Armar("todos");
        foreach (var ruta in Rutas)
        {
            var r = await m.CA.GetAsync(ruta);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            var bytes = await r.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        }
    }

    [Fact]
    public async Task No_fuga_el_csv_de_A_no_trae_filas_de_B()
    {
        var m = await Armar("nf");
        var texto = await (await m.CA.GetAsync("/reportes/dotacion.csv")).Content.ReadAsStringAsync();
        Assert.Contains("rcanf-1", texto);
        Assert.DoesNotContain("rcbnf", texto);
        Assert.DoesNotContain("Zoila", texto);
    }
}
