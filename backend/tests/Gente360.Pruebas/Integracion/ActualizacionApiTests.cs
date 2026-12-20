using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;

namespace Gente360.Pruebas.Integracion;

/// <summary>Actualizacion de datos: autoservicio (/me/actualizaciones) y RH (bandeja, aprobar, rechazar).</summary>
public class ActualizacionApiTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly (string, string)[] PermRh = [("actualizacion", "aprobar"), ("personas", "ver.todas")];

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient C)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await VacSiembra.Persona(d, inst, codigo, null, conPrograma: false);
        var u = await d.UsuarioPoblacion(inst, "yo@" + codigo + ".test", persona);
        return (d, inst, persona, d.Cliente(u, inst));
    }

    private static object Cambios(object? nombre = null, object? tipo = null, object? benef = null, object? numero = null) =>
        new { cambios = new { nombre, tipoIdentificacion = tipo, numeroIdentificacion = numero, beneficiarios = benef }, justificacion = "Correcci\u00f3n" };

    [Fact]
    public async Task Me_crea_solicitada_y_una_segunda_pendiente_da_409()
    {
        var (_, _, _, c) = await Entorno("ac-crea");
        var r = await c.PostAsJsonAsync("/me/actualizaciones", Cambios("Nuevo Nombre"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Solicitada", j.GetProperty("estado").GetString());
        Assert.Equal("Nuevo Nombre", j.GetProperty("cambios").GetProperty("Nombre").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/me/actualizaciones", Cambios("Otro"))).StatusCode);
        var lista = (await c.GetFromJsonAsync<List<JsonElement>>("/me/actualizaciones"))!;
        Assert.Single(lista);
    }

    [Fact]
    public async Task Me_cambios_invalidos_422()
    {
        var (_, _, _, c) = await Entorno("ac-inval");
        Assert.Equal((HttpStatusCode)422, (await c.PostAsJsonAsync("/me/actualizaciones", Cambios())).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await c.PostAsJsonAsync("/me/actualizaciones", Cambios("  "))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await c.PostAsJsonAsync("/me/actualizaciones", Cambios(tipo: "Marciano"))).StatusCode);
        var suma = new[]
        {
            new { nombre = "A", identificacion = "1", parentesco = "Hijo", porcentaje = 60m },
            new { nombre = "B", identificacion = "2", parentesco = "Hijo", porcentaje = 60m },
        };
        Assert.Equal((HttpStatusCode)422, (await c.PostAsJsonAsync("/me/actualizaciones", Cambios(benef: suma))).StatusCode);
        // Nada de lo anterior dejo una pendiente.
        Assert.Empty((await c.GetFromJsonAsync<List<JsonElement>>("/me/actualizaciones"))!);
    }

    [Fact]
    public async Task Me_cancela_la_propia_y_la_ajena_es_404()
    {
        var (d, inst, _, c) = await Entorno("ac-canc");
        var id = (await (await c.PostAsJsonAsync("/me/actualizaciones", Cambios("X"))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var otra = await VacSiembra.Persona(d, inst, "ac-canc-o", null, conPrograma: false);
        var c2 = d.Cliente(await d.UsuarioPoblacion(inst, "otro@ac-canc.test", otra), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await c2.PostAsync($"/me/actualizaciones/{id}/cancelar", null)).StatusCode);
        var r = await c.PostAsync($"/me/actualizaciones/{id}/cancelar", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Cancelada", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/me/actualizaciones/{id}/cancelar", null)).StatusCode);
    }

    [Fact]
    public async Task Rh_bandeja_requiere_permiso_y_trae_el_diff()
    {
        var (d, inst, _, c) = await Entorno("ac-band");
        await c.PostAsJsonAsync("/me/actualizaciones", Cambios("Diff Nombre"));
        var sin = d.Cliente(await d.UsuarioPoblacion(inst, "sin@ac-band.test", null, ("personas", "ver.todas")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetAsync("/actualizaciones/bandeja")).StatusCode);
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@ac-band.test", null, PermRh), inst);
        var j = await rh.GetFromJsonAsync<JsonElement>("/actualizaciones/bandeja");
        Assert.Equal(1, j.GetProperty("total").GetInt32());
        var it = j.GetProperty("items")[0];
        Assert.Equal("Diff Nombre", it.GetProperty("solicitud").GetProperty("cambios").GetProperty("Nombre").GetString());
        Assert.True(it.GetProperty("solicitud").TryGetProperty("valoresAnteriores", out _));
        Assert.False(string.IsNullOrWhiteSpace(it.GetProperty("persona").GetProperty("nombre").GetString()));
    }

    [Fact]
    public async Task Rh_aprueba_y_aplica_a_la_persona()
    {
        var (d, inst, _, c) = await Entorno("ac-apr");
        var id = (await (await c.PostAsJsonAsync("/me/actualizaciones", Cambios("Aplicado", tipo: "Dimex"))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var sin = d.Cliente(await d.UsuarioPoblacion(inst, "sin@ac-apr.test", null, ("personas", "ver.todas")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.PostAprobarAsync($"/actualizaciones/{id}/aprobar")).StatusCode);
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@ac-apr.test", null, PermRh), inst);
        var r = await rh.PostAprobarAsync($"/actualizaciones/{id}/aprobar");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Aprobada", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estado").GetString());
        var p = await c.GetFromJsonAsync<JsonElement>("/me/persona");
        Assert.Equal("Aplicado", p.GetProperty("nombre").GetString());
        Assert.Equal("Dimex", p.GetProperty("tipoIdentificacion").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await rh.PostAprobarAsync($"/actualizaciones/{id}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Rh_aprobar_con_identificacion_duplicada_da_409_sin_tocar_la_persona()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ac-dup");
        var mia = await VacSiembra.Persona(d, inst, "ac-dup", null, conPrograma: false);
        // Otra persona YA ocupa la identificacion canonica (mayusculas) en la misma institucion.
        await using (var db = d.Admin())
        {
            db.Personas.Add(new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "DUP-OTRA",
                Nombre = "Otra", PrimerApellido = "P", Estado = EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
                FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "yo@ac-dup.test", mia), inst);
        var numOriginal = (await c.GetFromJsonAsync<JsonElement>("/me/persona")).GetProperty("numeroIdentificacion").GetString();
        // Se pide el MISMO numero en minusculas: la normalizacion (Trim+ToUpper) lo vuelve "DUP-OTRA" y choca con el indice UNIQUE.
        var id = (await (await c.PostAsJsonAsync("/me/actualizaciones", Cambios(tipo: "Cedula", numero: "dup-otra"))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@ac-dup.test", null, PermRh), inst);
        var r = await rh.PostAprobarAsync($"/actualizaciones/{id}/aprobar");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        // La persona quedo intacta (identidad sin cambios).
        Assert.Equal(numOriginal, (await c.GetFromJsonAsync<JsonElement>("/me/persona")).GetProperty("numeroIdentificacion").GetString());
        // La solicitud sigue Solicitada (aprobable): no se resolvio.
        var lista = (await c.GetFromJsonAsync<List<JsonElement>>("/me/actualizaciones"))!;
        Assert.Equal("Solicitada", lista.Single(x => x.GetProperty("id").GetInt64() == id).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Rh_no_aprueba_su_propia_solicitud()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ac-own");
        var persona = await VacSiembra.Persona(d, inst, "ac-own", null, conPrograma: false);
        var yo = d.Cliente(await d.UsuarioPoblacion(inst, "yo@ac-own.test", persona, PermRh), inst);
        var id = (await (await yo.PostAsJsonAsync("/me/actualizaciones", Cambios("Propio"))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await yo.PostAprobarAsync($"/actualizaciones/{id}/aprobar")).StatusCode);
    }

    [Fact]
    public async Task Rh_rechaza_requiere_motivo()
    {
        var (d, inst, _, c) = await Entorno("ac-rech");
        var id = (await (await c.PostAsJsonAsync("/me/actualizaciones", Cambios("R"))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@ac-rech.test", null, PermRh), inst);
        Assert.Equal((HttpStatusCode)422, (await rh.PostAsJsonAsync($"/actualizaciones/{id}/rechazar", new { motivo = "  " })).StatusCode);
        var r = await rh.PostAsJsonAsync($"/actualizaciones/{id}/rechazar", new { motivo = "Sin respaldo" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Rechazada", j.GetProperty("estado").GetString());
        Assert.Equal("Sin respaldo", j.GetProperty("motivoResolucion").GetString());
        Assert.NotEqual("R", (await c.GetFromJsonAsync<JsonElement>("/me/persona")).GetProperty("nombre").GetString());
    }

    // Inc 22: step-up en el aprobar de actualizaciones de datos.
    [Fact]
    public async Task StepUp_aprobar_sin_cabeceras_400_y_con_clave_correcta_aprueba()
    {
        var (d, inst, _, c) = await Entorno("ac-su");
        var id = (await (await c.PostAsJsonAsync("/me/actualizaciones", Cambios("Aplicado Su"))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@ac-su.test", null, PermRh), inst);

        Assert.Equal(HttpStatusCode.BadRequest, (await rh.PostAsync($"/actualizaciones/{id}/aprobar", null)).StatusCode);
        Assert.NotEqual("Aplicado Su", (await c.GetFromJsonAsync<JsonElement>("/me/persona")).GetProperty("nombre").GetString());

        Assert.Equal(HttpStatusCode.OK, (await rh.PostAprobarAsync($"/actualizaciones/{id}/aprobar")).StatusCode);
        Assert.Equal("Aplicado Su", (await c.GetFromJsonAsync<JsonElement>("/me/persona")).GetProperty("nombre").GetString());
    }
}
