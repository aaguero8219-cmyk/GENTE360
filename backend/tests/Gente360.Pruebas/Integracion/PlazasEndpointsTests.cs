using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Endpoints /plazas: gate plazas.ver (lectura) y plazas.gestionar (escritura), movimientos, dotacion, CSV y aislamiento.</summary>
public class PlazasEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Mundo(DatosTenant Datos, long Inst, HttpClient Rh, HttpClient SoloVer, HttpClient Sin);

    private async Task<Mundo> Armar(string tag)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plz-e-" + tag);
        var rh = await d.Usuario(inst, $"rh@plz-{tag}.test", false, ("plazas", "ver"), ("plazas", "gestionar"));
        var ver = await d.Usuario(inst, $"ver@plz-{tag}.test", false, ("plazas", "ver"));
        var sin = await d.Usuario(inst, $"sin@plz-{tag}.test", false, ("personas", "ver"));
        return new Mundo(d, inst, d.Cliente(rh, inst), d.Cliente(ver, inst), d.Cliente(sin, inst));
    }

    private static object Alta(string numero, long? unidadId = null) => new
    {
        numero, clase = "Profesional 1", jornada = "Completa", unidadId, condicion = "Propiedad",
        categoriaSalarial = "C1", montoBase = 1000m, partida = "PART-1", justificacion = "alta inicial", fecha = "2026-01-01",
    };

    private static async Task<long> Crear(HttpClient c, string numero, long? unidadId = null)
    {
        var r = await c.PostAsJsonAsync("/plazas", Alta(numero, unidadId));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task<long> SembrarUnidad(DatosTenant d, long inst, string nombre)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + Guid.NewGuid().ToString("N")[..6], Nombre = nombre };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task Ocupar(DatosTenant d, long inst, long plazaId, string cedula)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula,
            Nombre = "Ana", PrimerApellido = "Mora", SegundoApellido = "Vega", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = p.Id, Puesto = "Profesional", Clase = "Profesional 1", Jornada = "Completa",
            Condicion = Condicion.Propiedad, VigenciaDesde = new DateOnly(2020, 1, 1), PlazaId = plazaId, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Lectura_exige_plazas_ver_y_pagina()
    {
        var m = await Armar("lec");
        await Crear(m.Rh, "L-1");
        await Crear(m.Rh, "L-2");

        Assert.Equal(HttpStatusCode.Forbidden, (await m.Sin.GetAsync("/plazas")).StatusCode);
        var r = await m.SoloVer.GetAsync("/plazas?pagina=1&tamano=1");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, j.GetProperty("total").GetInt32());
        Assert.Single(j.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Escritura_exige_plazas_gestionar()
    {
        var m = await Armar("esc");
        Assert.Equal(HttpStatusCode.Forbidden, (await m.SoloVer.PostAsJsonAsync("/plazas", Alta("E-1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Sin.PostAsJsonAsync("/plazas", Alta("E-1"))).StatusCode);

        var id = await Crear(m.Rh, "E-1");
        var lista = await m.SoloVer.GetFromJsonAsync<JsonElement>("/plazas?numero=E-1");
        Assert.Equal("E-1", lista.GetProperty("items")[0].GetProperty("numero").GetString());

        // duplicado -> 409
        Assert.Equal(HttpStatusCode.Conflict, (await m.Rh.PostAsJsonAsync("/plazas", Alta("E-1"))).StatusCode);
        // quien solo ve no puede mover
        Assert.Equal(HttpStatusCode.Forbidden, (await m.SoloVer.PostAsJsonAsync($"/plazas/{id}/congelar", new { justificacion = "x" })).StatusCode);
    }

    [Fact]
    public async Task Movimientos_se_aplican_y_la_regla_fallida_da_409()
    {
        var m = await Armar("mov");
        var id = await Crear(m.Rh, "M-1");

        Assert.Equal(HttpStatusCode.OK, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/trasladar", new { unidadId = (long?)null, justificacion = "t" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/reclasificar", new { clase = "Profesional 2", jornada = "Completa", condicion = "Interino", justificacion = "r" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/presupuesto", new { categoriaSalarial = "C2", montoBase = 2000m, partida = "PART-2", justificacion = "p" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/congelar", new { justificacion = "c" })).StatusCode);
        // ya congelada -> 409
        Assert.Equal(HttpStatusCode.Conflict, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/congelar", new { justificacion = "c" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/reactivar", new { justificacion = "a" })).StatusCode);

        var d = await m.Rh.GetFromJsonAsync<JsonElement>($"/plazas/{id}");
        Assert.Equal("Profesional 2", d.GetProperty("plaza").GetProperty("clase").GetString());
        Assert.Equal("PART-2", d.GetProperty("plaza").GetProperty("partida").GetString());
        Assert.Equal(JsonValueKind.Null, d.GetProperty("ocupante").ValueKind);
        Assert.True(d.GetProperty("movimientos").GetArrayLength() >= 6);

        // sin justificacion -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/congelar", new { justificacion = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/eliminar", new { justificacion = "e" })).StatusCode);
        // eliminada -> 409
        Assert.Equal(HttpStatusCode.Conflict, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/congelar", new { justificacion = "c" })).StatusCode);
    }

    [Fact]
    public async Task Trasladar_a_una_unidad_inexistente_da_400_con_mensaje_de_unidad()
    {
        var m = await Armar("tras-uni");
        var id = await Crear(m.Rh, "TU-1");

        var r = await m.Rh.PostAsJsonAsync($"/plazas/{id}/trasladar", new { unidadId = 999999L, justificacion = "t" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var cuerpo = await r.Content.ReadAsStringAsync();
        Assert.Contains("unidad", cuerpo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("estado", cuerpo, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Trasladar_una_plaza_ocupada_da_409_requiere_vacante()
    {
        var m = await Armar("tras-ocu");
        var u = await SembrarUnidad(m.Datos, m.Inst, "destino");
        var id = await Crear(m.Rh, "TO-1");
        await Ocupar(m.Datos, m.Inst, id, "plz-tras-ocu");

        var r = await m.Rh.PostAsJsonAsync($"/plazas/{id}/trasladar", new { unidadId = u, justificacion = "t" });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Eliminar_una_plaza_ocupada_da_409_y_el_detalle_trae_ocupante()
    {
        var m = await Armar("ocu");
        var id = await Crear(m.Rh, "O-1");
        await Ocupar(m.Datos, m.Inst, id, "plz-ocu-1");

        Assert.Equal(HttpStatusCode.Conflict, (await m.Rh.PostAsJsonAsync($"/plazas/{id}/eliminar", new { justificacion = "e" })).StatusCode);
        var d = await m.SoloVer.GetFromJsonAsync<JsonElement>($"/plazas/{id}");
        Assert.StartsWith("Ana", d.GetProperty("ocupante").GetProperty("personaNombre").GetString());
    }

    [Fact]
    public async Task Dotacion_y_csv_con_neutralizacion_de_formulas()
    {
        var m = await Armar("dot");
        var u = await SembrarUnidad(m.Datos, m.Inst, "=HYPERLINK(1)");
        var a = await Crear(m.Rh, "D-1", u);
        await Crear(m.Rh, "D-2", u);
        await Ocupar(m.Datos, m.Inst, a, "plz-dot-1");

        Assert.Equal(HttpStatusCode.Forbidden, (await m.Sin.GetAsync("/plazas/dotacion")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Sin.GetAsync("/plazas/dotacion.csv")).StatusCode);

        var dot = await m.SoloVer.GetFromJsonAsync<JsonElement>("/plazas/dotacion");
        var fila = dot.EnumerateArray().Single();
        Assert.Equal(2, fila.GetProperty("plazas").GetInt32());
        Assert.Equal(1, fila.GetProperty("ocupadas").GetInt32());
        Assert.Equal(1, fila.GetProperty("vacantes").GetInt32());

        var r = await m.SoloVer.GetAsync("/plazas/dotacion.csv");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/csv", r.Content.Headers.ContentType!.MediaType);
        var csv = (await r.Content.ReadAsStringAsync()).TrimStart('\uFEFF');
        var lineas = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("Unidad,", lineas[0]);
        Assert.Equal(2, lineas.Length);
        Assert.StartsWith("'=HYPERLINK(1),", lineas[1]);
    }

    [Fact]
    public async Task Una_plaza_de_otra_institucion_no_se_ve_ni_se_mueve()
    {
        var a = await Armar("ais-a");
        var b = await Armar("ais-b");
        var idB = await Crear(b.Rh, "AIS-B");

        Assert.Equal(HttpStatusCode.NotFound, (await a.Rh.GetAsync($"/plazas/{idB}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Rh.PostAsJsonAsync($"/plazas/{idB}/congelar", new { justificacion = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Rh.PostAsJsonAsync($"/plazas/{idB}/eliminar", new { justificacion = "x" })).StatusCode);
        var lista = await a.Rh.GetFromJsonAsync<JsonElement>("/plazas?numero=AIS-B");
        Assert.Equal(0, lista.GetProperty("total").GetInt32());
    }
}
