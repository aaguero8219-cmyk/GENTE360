using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class AtestadosFechasTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static object Cap(string? reconocimiento, string? vencimiento, string inicio = "2024-03-01") => new
    {
        nombre = "Seguridad de la informaci\u00f3n", entidadOrganizadora = "INA", modalidad = "Aprovechamiento", horas = 8, fechaInicio = inicio,
        fechaFin = "2024-03-05", areaTematica = "Seguridad", financiamientoInstitucional = true, certificado = "CERT-1",
        fechaReconocimiento = reconocimiento, fechaVencimiento = vencimiento,
    };

    [Fact]
    public async Task Capacitacion_guarda_y_devuelve_fechas_de_reconocimiento_y_vencimiento()
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "atf-cap");
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap("2024-04-01", "2027-04-01"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var lista = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/atestados");
        var fila = lista.GetProperty("capacitaciones").EnumerateArray().Single();
        Assert.Equal("2024-04-01", fila.GetProperty("fechaReconocimiento").GetString());
        Assert.Equal("2027-04-01", fila.GetProperty("fechaVencimiento").GetString());
    }

    [Fact]
    public async Task Grado_guarda_y_devuelve_fecha_de_reconocimiento()
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "atf-gra");
        long nivel, inst, pais;
        await using (var db = new DatosTenant(pg).Admin())
        {
            nivel = await db.NivelesAcademicos.Select(x => x.Id).FirstAsync();
            inst = await db.InstitucionesEducativas.Select(x => x.Id).FirstAsync();
            pais = await db.Paises.Select(x => x.Id).FirstAsync();
        }
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/grados", new
        {
            nivelAcademicoId = nivel, institucionEducativaId = inst, paisId = pais, carrera = "Inform\u00e1tica",
            titulo = "Licenciatura", fechaObtencion = "2015-12-01", numeroTituloRegistro = "REG-1", fechaReconocimiento = "2016-02-10", tipoCategoria = "Profesional",
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var lista = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/atestados");
        Assert.Equal("2016-02-10", lista.GetProperty("grados").EnumerateArray().Single().GetProperty("fechaReconocimiento").GetString());
    }

    [Theory]
    [InlineData(null, "2024-02-01")]
    [InlineData("2024-06-01", "2024-05-01")]
    public async Task Capacitacion_rechaza_vencimiento_anterior_al_inicio_o_al_reconocimiento(string? reconocimiento, string vencimiento)
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "atf-val" + (reconocimiento is null ? "a" : "b"));
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap(reconocimiento, vencimiento));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
