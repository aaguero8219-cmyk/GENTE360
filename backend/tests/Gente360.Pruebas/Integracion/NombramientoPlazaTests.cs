using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Plazas;
using Microsoft.EntityFrameworkCore;
using static Gente360.Pruebas.Integracion.NombramientosTests;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// El alta de nombramiento (Inc 11) ocupa una plaza vacante: debe exigir la plaza, validar el calce
/// (Unidad + Clase + Jornada, NO la condicion), exigir que este Activa y de la misma institucion, y
/// delegar la ocupacion exclusiva a la restriccion de la base (una plaza, un ocupante vigente).
/// </summary>
public class NombramientoPlazaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> SembrarUnidad(DatosTenant d, long inst, string sufijo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + sufijo, Nombre = "Unidad " + sufijo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> OtraPersona(HttpClient c, string sufijo)
    {
        var r = await c.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = "2-" + sufijo, nombre = "Beto", primerApellido = "Soto",
            fechaIngreso = "2020-01-01",
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    [Fact]
    public async Task Alta_con_plaza_activa_que_calza_ocupa_la_plaza()
    {
        var (datos, inst, c, p) = await Entorno(pg, "npl-ok");
        var plaza = await SembrarPlaza(datos, inst, "P-OK-1");

        var r = await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: plaza));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);

        await using var db = datos.Admin();
        var n = await db.Nombramientos.SingleAsync(x => x.InstitucionId == inst && x.PersonaId == p);
        Assert.Equal(plaza, n.PlazaId);
    }

    [Fact]
    public async Task Alta_sin_plaza_responde_400()
    {
        var (_, _, c, p) = await Entorno(pg, "npl-sin");
        var r = await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Plaza_inexistente_es_PlazaInvalida_400()
    {
        var (_, _, c, p) = await Entorno(pg, "npl-inex");
        var r = await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: 999999));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Plaza_congelada_es_PlazaInvalida_400()
    {
        var (datos, inst, c, p) = await Entorno(pg, "npl-cong");
        var plaza = await SembrarPlaza(datos, inst, "P-CONG", estado: EstadoPlaza.Congelada);
        var r = await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: plaza));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Plaza_eliminada_es_PlazaInvalida_400()
    {
        var (datos, inst, c, p) = await Entorno(pg, "npl-elim");
        var plaza = await SembrarPlaza(datos, inst, "P-ELIM", estado: EstadoPlaza.Eliminada);
        var r = await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: plaza));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Plaza_que_no_calza_es_PlazaInvalida_400()
    {
        var (datos, inst, c, p) = await Entorno(pg, "npl-calce");
        // clase distinta -> no calza
        var claseDistinta = await SembrarPlaza(datos, inst, "P-CL", clase: "Tecnico 1");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: claseDistinta))).StatusCode);
        // jornada distinta -> no calza
        var jornadaDistinta = await SembrarPlaza(datos, inst, "P-JO", jornada: "Media");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: jornadaDistinta))).StatusCode);
        // unidad distinta (plaza en una unidad, nombramiento sin unidad) -> no calza
        var unidad = await SembrarUnidad(datos, inst, "calce");
        var unidadDistinta = await SembrarPlaza(datos, inst, "P-UN", unidadId: unidad);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: unidadDistinta))).StatusCode);
    }

    [Fact]
    public async Task Plaza_ya_ocupada_es_PlazaOcupada_409()
    {
        var (datos, inst, c, p) = await Entorno(pg, "npl-ocu");
        var otra = await OtraPersona(c, "npl-ocu");
        var plaza = await SembrarPlaza(datos, inst, "P-OCU");

        Assert.Equal(HttpStatusCode.Created,
            (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: plaza))).StatusCode);
        // otra persona, misma plaza, rango solapado -> la ocupacion exclusiva lo rechaza
        var r = await c.PostAsJsonAsync($"/personas/{otra}/nombramientos", Nuevo("Suplente", "2020-01-01", plazaId: plaza));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Condicion_distinta_del_nombramiento_se_permite()
    {
        var (datos, inst, c, p) = await Entorno(pg, "npl-cond");
        // plaza en propiedad, nombramiento interino: el calce no mira la condicion
        var plaza = await SembrarPlaza(datos, inst, "P-COND", condicion: Gente360.Dominio.Expediente.Condicion.Propiedad);
        var r = await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", condicion: "Interino", plazaId: plaza));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    [Fact]
    public async Task Al_cesar_se_libera_la_plaza_y_puede_reocuparse()
    {
        var (datos, inst, c, p) = await Entorno(pg, "npl-lib");
        var otra = await OtraPersona(c, "npl-lib");
        var plaza = await SembrarPlaza(datos, inst, "P-LIB");

        Assert.Equal(HttpStatusCode.Created,
            (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", plazaId: plaza))).StatusCode);
        // cerrar el nombramiento (fija VigenciaHasta): la plaza queda vacante a partir de la fecha
        Assert.Equal(HttpStatusCode.Created,
            (await c.PostAsJsonAsync($"/personas/{p}/cese", new { motivo = "Renuncia", fecha = "2023-01-01", numeroAccionPersonal = "AP-L" })).StatusCode);
        // reocupar la MISMA plaza con otra persona desde la fecha de liberacion
        var r = await c.PostAsJsonAsync($"/personas/{otra}/nombramientos", Nuevo("Sucesor", "2023-01-01", plazaId: plaza));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }
}
