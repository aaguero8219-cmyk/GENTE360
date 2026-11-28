using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gente360.Pruebas.Integracion;

public class AtestadosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static object Cap(decimal horas = 8, string inicio = "2024-03-01", string? fin = "2024-03-05") => new
    {
        nombre = "Seguridad de la informaci\u00f3n", entidadOrganizadora = "INA", modalidad = "Aprovechamiento", horas, fechaInicio = inicio, fechaFin = fin,
    };

    public static IEnumerable<object[]> Tipos() =>
    [
        ["grados", new { titulo = "Licenciatura en Inform\u00e1tica", institucionNombre = "UCR", fechaObtencion = "2015-12-01" }],
        ["certificaciones", new { nombre = "CISSP", entidadEmisora = "ISC2", fechaEmision = "2022-01-01", fechaVencimiento = "2025-01-01" }],
        ["capacitaciones", Cap()],
        ["experiencias", new { empleador = "ICE", puesto = "Analista", sectorPublico = true, fechaInicio = "2010-01-01", fechaFin = "2014-01-01" }],
        ["idiomas", new { nombre = "Ingl\u00e9s", nivel = "B2" }],
    ];

    [Theory]
    [MemberData(nameof(Tipos))]
    public async Task Atestado_nace_pendiente(string tipo, object cuerpo)
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "ate-" + tipo[..4]);
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/{tipo}", cuerpo);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("Pendiente", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estadoVerificacion").GetString());

        var lista = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/atestados");
        var fila = lista.GetProperty(tipo).EnumerateArray().Single();
        Assert.Equal("Pendiente", fila.GetProperty("estadoVerificacion").GetString());
    }

    [Fact]
    public async Task Capacitacion_rechaza_fecha_fin_anterior_a_inicio()
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "ate-fec");
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap(8, "2024-03-05", "2024-03-01"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("anterior", await r.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    [InlineData(1.55)]
    public async Task Capacitacion_horas_debe_ser_positiva(double horas)
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "ate-hor" + (int)(horas * 100));
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap((decimal)horas));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        // horas ausentes tambien es invalido
        var sin = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", new { nombre = "X", modalidad = "Asistencia", fechaInicio = "2024-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, sin.StatusCode);
        // un decimal esta bien
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap(1.5m))).StatusCode);
    }

    [Fact]
    public async Task No_existe_endpoint_de_verificacion_en_inc1()
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "ate-ver");
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap());
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        foreach (var ruta in new[] { $"/personas/{p}/atestados/capacitaciones/{id}/verificar", $"/personas/{p}/atestados/verificar" })
        {
            var v = await c.PostAsJsonAsync(ruta, new { });
            Assert.True(v.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed, $"{ruta} -> {v.StatusCode}");
        }
    }

    [Fact]
    public async Task Atestados_exigen_permisos_y_aislan_instituciones()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "ate-aut");
        await c.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "Franc\u00e9s", nivel = "A2" });

        var lector = datos.Cliente(await datos.Usuario(inst, "lee@ate-aut.test", permisos: [("personas", "ver")]), inst);
        Assert.Equal(HttpStatusCode.OK, (await lector.GetAsync($"/personas/{p}/atestados")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "X", nivel = "A1" })).StatusCode);

        var (_, _, otro, _) = await NombramientosTests.Entorno(pg, "ate-otr");
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/personas/{p}/atestados")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "X", nivel = "A1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "X", nivel = "Z9" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/personas/{p}/atestados/otros", new { })).StatusCode);
    }
}
