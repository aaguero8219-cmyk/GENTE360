using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class NombramientosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    public record NombramientoDto(long Id, long PersonaId, string Puesto, string Clase, string? Especialidad,
        long? UnidadId, string Jornada, string Condicion, string? NumeroAccionPersonal, DateOnly VigenciaDesde, DateOnly? VigenciaHasta);

    public static object Nuevo(string puesto, string desde, string? hasta = null, string condicion = "Propiedad", long? unidadId = null, long? plazaId = null) => new
    {
        puesto, clase = "Profesional 1", especialidad = "TI", unidadId, jornada = "Completa", condicion,
        numeroAccionPersonal = "AP-" + puesto, vigenciaDesde = desde, vigenciaHasta = hasta, plazaId,
    };

    /// <summary>
    /// Provisiona (contexto admin) una plaza que CALZA con el nombramiento por defecto de <see cref="Nuevo"/>
    /// (Clase "Profesional 1", Jornada "Completa") y devuelve su id, para que el alta por el endpoint la ocupe.
    /// Ajuste de unidad/clase/jornada/estado/condicion para los casos de no-calce o plaza no disponible.
    /// </summary>
    public static async Task<long> SembrarPlaza(DatosTenant d, long inst, string numero, long? unidadId = null,
        string clase = "Profesional 1", string jornada = "Completa", EstadoPlaza estado = EstadoPlaza.Activa,
        Condicion condicion = Condicion.Propiedad)
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = clase, Jornada = jornada, UnidadId = unidadId,
            Condicion = condicion, Estado = estado, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    public static async Task<(DatosTenant Datos, long Inst, HttpClient Cliente, long Persona)> Entorno(PostgresFixture pg, string codigo)
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion(codigo);
        var u = await datos.Usuario(inst, $"rh@{codigo}.test", permisos: [("personas", "ver"), ("personas", "editar")]);
        var c = datos.Cliente(u, inst);
        var r = await c.PostAsJsonAsync("/personas", new
        {
            tipoIdentificacion = "Cedula", numeroIdentificacion = "1-" + codigo, nombre = "Ana", primerApellido = "Mora",
            fechaIngreso = "2020-01-01",
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetInt64();
        return (datos, inst, c, id);
    }

    [Fact]
    public async Task Vigente_en_fecha_resuelve_un_unico_nombramiento()
    {
        var (datos, inst, c, p) = await Entorno(pg, "nom-vig");
        var plaza = await SembrarPlaza(datos, inst, "P-VIG"); // dos nombramientos contiguos de la misma persona ocupan la misma plaza sin solape
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Analista", "2020-01-01", "2022-01-01", "Interino", plazaId: plaza))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Senior", "2022-01-01", plazaId: plaza))).StatusCode);

        var a = await c.GetFromJsonAsync<NombramientoDto>($"/personas/{p}/nombramientos/vigente?fecha=2021-06-15");
        Assert.Equal("Analista", a!.Puesto);
        // el limite superior es exclusivo: el 2022-01-01 ya rige el siguiente
        var b = await c.GetFromJsonAsync<NombramientoDto>($"/personas/{p}/nombramientos/vigente?fecha=2022-01-01");
        Assert.Equal("Senior", b!.Puesto);
        Assert.Equal("Propiedad", b.Condicion);
        var antes = await c.GetAsync($"/personas/{p}/nombramientos/vigente?fecha=2019-01-01");
        Assert.Equal(HttpStatusCode.NotFound, antes.StatusCode);
    }

    [Fact]
    public async Task Nombramiento_solapado_se_rechaza()
    {
        var (datos, inst, c, p) = await Entorno(pg, "nom-sol");
        var plaza = await SembrarPlaza(datos, inst, "P-SOL");
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("A", "2020-01-01", "2022-01-01", plazaId: plaza))).StatusCode);

        var r = await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("B", "2021-06-01", plazaId: plaza));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        // abierto contra abierto tambien cruza
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("C", "2022-01-01", plazaId: plaza))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("D", "2030-01-01", plazaId: plaza))).StatusCode);

        // la restriccion vive en la base: un INSERT directo tambien falla
        await using var db = datos.Admin();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO nombramiento (institucion_id, persona_id, puesto, clase, jornada, condicion, vigencia_desde, vigencia_hasta, fecha_creacion) VALUES ({inst}, {p}, 'X', 'X', 'X', 'Propiedad', '2020-06-01', '2020-07-01', now())"));
        Assert.Contains("23P01", ex.ToString());
    }

    [Fact]
    public async Task Historial_se_lista_ordenado_por_vigencia()
    {
        var (datos, inst, c, p) = await Entorno(pg, "nom-his");
        var plaza = await SembrarPlaza(datos, inst, "P-HIS");
        await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Tercero", "2024-01-01", plazaId: plaza));
        await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Primero", "2020-01-01", "2022-01-01", plazaId: plaza));
        await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("Segundo", "2022-01-01", "2024-01-01", plazaId: plaza));

        var lista = await c.GetFromJsonAsync<List<NombramientoDto>>($"/personas/{p}/nombramientos");
        Assert.Equal(["Primero", "Segundo", "Tercero"], lista!.Select(n => n.Puesto));
    }

    [Fact]
    public async Task Nombramiento_valida_y_exige_permisos_y_aisla_instituciones()
    {
        var (datos, inst, c, p) = await Entorno(pg, "nom-val");
        var plaza = await SembrarPlaza(datos, inst, "P-VAL");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("A", "2022-01-01", "2021-01-01", plazaId: plaza))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("A", "2022-01-01", null, "Otra", plazaId: plaza))).StatusCode);
        // sin plaza -> 400 (la plaza es obligatoria)
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("A", "2022-01-01"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync("/personas/999999/nombramientos", Nuevo("A", "2022-01-01", plazaId: plaza))).StatusCode);

        var lector = datos.Cliente(await datos.Usuario(inst, "lee@nom-val.test", permisos: [("personas", "ver")]), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("A", "2022-01-01", plazaId: plaza))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lector.GetAsync($"/personas/{p}/nombramientos")).StatusCode);

        // otra institucion no ve la persona ni sus nombramientos
        var (_, _, otro, _) = await Entorno(pg, "nom-val2");
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/personas/{p}/nombramientos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.PostAsJsonAsync($"/personas/{p}/nombramientos", Nuevo("A", "2022-01-01", plazaId: plaza))).StatusCode);
    }
}
