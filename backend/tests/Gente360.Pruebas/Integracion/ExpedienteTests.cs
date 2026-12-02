using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gente360.Pruebas.Integracion;

public class ExpedienteTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Expediente_agrega_persona_nombramiento_vigente_y_antiguedad()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "exp-res");
        await c.PostAsJsonAsync($"/personas/{p}/nombramientos", NombramientosTests.Nuevo("Analista", "2020-01-01", plazaId: await NombramientosTests.SembrarPlaza(datos, inst, "P-EXP-RES")));
        await c.PostAsJsonAsync($"/personas/{p}/atestados/certificaciones",
            new { nombre = "CISSP", entidadEmisora = "ISC2", fechaEmision = "2022-01-01" });
        await c.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "Ingl\u00e9s", nivel = "B2" });

        var r = await c.GetAsync($"/personas/{p}/expediente");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var e = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Ana", e.GetProperty("persona").GetProperty("nombre").GetString());
        Assert.Equal("Activo", e.GetProperty("persona").GetProperty("estado").GetString());
        Assert.Equal("Analista", e.GetProperty("nombramientoVigente").GetProperty("puesto").GetString());
        Assert.True(e.GetProperty("antiguedad").GetProperty("anios").GetInt32() >= 5);
        var at = e.GetProperty("atestados");
        Assert.Equal(2, at.GetProperty("total").GetInt32());
        Assert.Equal(1, at.GetProperty("certificaciones").GetInt32());
        Assert.Equal(2, at.GetProperty("porEstado").GetProperty("Pendiente").GetInt32());
        Assert.Equal(0, e.GetProperty("documentos").GetInt32());
    }

    [Fact]
    public async Task Linea_tiempo_ordena_cronologicamente_e_incluye_ingreso_nombramientos_atestados_y_cese()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "exp-lt");
        var plaza = await NombramientosTests.SembrarPlaza(datos, inst, "P-EXP-LT");
        // se crean fuera de orden cronologico a proposito
        await c.PostAsJsonAsync($"/personas/{p}/nombramientos", NombramientosTests.Nuevo("Senior", "2022-01-01", plazaId: plaza));
        await c.PostAsJsonAsync($"/personas/{p}/nombramientos", NombramientosTests.Nuevo("Analista", "2020-01-01", "2022-01-01", "Interino", plazaId: plaza));
        await c.PostAsJsonAsync($"/personas/{p}/atestados/certificaciones",
            new { nombre = "CISSP", entidadEmisora = "ISC2", fechaEmision = "2023-06-01" });
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/cese",
            new { motivo = "Renuncia", fecha = "2025-03-31", numeroAccionPersonal = "AP-1" })).StatusCode);

        var r = await c.GetAsync($"/personas/{p}/linea-tiempo");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var ev = (await r.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        var tipos = ev.Select(x => x.GetProperty("tipo").GetString()).ToList();
        Assert.Equal(["Ingreso", "Nombramiento", "Nombramiento", "Certificacion", "Cese"], tipos);
        var fechas = ev.Select(x => x.GetProperty("fecha").GetString()!).ToList();
        Assert.Equal(fechas.OrderBy(f => f, StringComparer.Ordinal).ToList(), fechas);
        Assert.Contains("Analista", ev[1].GetProperty("descripcion").GetString());
        Assert.Contains("Senior", ev[2].GetProperty("descripcion").GetString());
    }

    [Fact]
    public async Task Exige_permiso_y_otra_institucion_obtiene_404()
    {
        var (datos, inst, _, p) = await NombramientosTests.Entorno(pg, "exp-seg");
        var sin = datos.Cliente(await datos.Usuario(inst, "x@exp-seg.test"), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetAsync($"/personas/{p}/expediente")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetAsync($"/personas/{p}/linea-tiempo")).StatusCode);

        var (_, _, otro, _) = await NombramientosTests.Entorno(pg, "exp-seg2");
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/personas/{p}/expediente")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/personas/{p}/linea-tiempo")).StatusCode);
    }
}
