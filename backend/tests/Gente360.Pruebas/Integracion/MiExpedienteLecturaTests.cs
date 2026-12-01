using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Documentos;
using Gente360.Dominio.Expediente;

namespace Gente360.Pruebas.Integracion;

public class MiExpedienteLecturaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly string[] Rutas = ["/me/persona", "/me/expediente", "/me/nombramientos", "/me/antiguedad", "/me/documentos"];

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient C)> Entorno(string codigo, string nombre)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long persona;
        await using (var db = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "me-" + codigo,
                Nombre = nombre, PrimerApellido = "Mora", Correo = nombre + "@x.test", Estado = EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
                ContactosEmergenciaJson = "[{\"nombre\":\"Luis\",\"telefono\":\"8888\"}]",
                CamposAdicionalesJson = "{\"secreto\":\"x\"}", FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = persona, Puesto = "Puesto-" + nombre, Clase = "C", Jornada = "TC",
                Condicion = Condicion.Propiedad, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            var tipo = new TipoDocumental { InstitucionId = inst, Codigo = "T", Nombre = "Tipo" };
            db.TiposDocumentales.Add(tipo);
            await db.SaveChangesAsync();
            foreach (var conf in new[] { NivelConfidencialidad.Normal, NivelConfidencialidad.Confidencial, NivelConfidencialidad.Reservado })
                db.Documentos.Add(new Documento
                {
                    InstitucionId = inst, PersonaId = persona, TipoDocumentalId = tipo.Id, Nombre = $"{conf}-{nombre}.pdf",
                    HuellaSha256 = new string('a', 64), ReferenciaObjeto = "ref", TamanoBytes = 1, Confidencialidad = conf,
                    Fecha = DateTimeOffset.UtcNow,
                });
            await db.SaveChangesAsync();
        }
        var u = await d.UsuarioPoblacion(inst, $"{nombre}@{codigo}.test", persona);
        return (d, inst, persona, d.Cliente(u, inst));
    }

    [Fact]
    public async Task Cada_lectura_devuelve_los_datos_de_su_persona()
    {
        var (_, _, persona, c) = await Entorno("mel-ok", "Ana");

        var p = await c.GetFromJsonAsync<JsonElement>("/me/persona");
        Assert.Equal(persona, p.GetProperty("id").GetInt64());
        Assert.Equal("Ana", p.GetProperty("nombre").GetString());
        Assert.Equal("Cedula", p.GetProperty("tipoIdentificacion").GetString());
        Assert.Equal("Luis", p.GetProperty("contactosEmergencia")[0].GetProperty("nombre").GetString());
        Assert.Equal(0, p.GetProperty("beneficiarios").GetArrayLength());
        Assert.False(p.TryGetProperty("camposAdicionalesJson", out _));
        Assert.False(p.TryGetProperty("camposAdicionales", out _));

        var e = await c.GetFromJsonAsync<JsonElement>("/me/expediente");
        Assert.Equal(persona, e.GetProperty("persona").GetProperty("id").GetInt64());
        // Documentos cuenta solo los normales (1 de los 3 sembrados), igual que /me/documentos.
        Assert.Equal(1, e.GetProperty("documentos").GetInt32());

        var n = await c.GetFromJsonAsync<JsonElement>("/me/nombramientos");
        Assert.Equal("Puesto-Ana", n.EnumerateArray().Single().GetProperty("puesto").GetString());

        var a = await c.GetFromJsonAsync<JsonElement>("/me/antiguedad");
        Assert.Equal(persona, a.GetProperty("personaId").GetInt64());
        Assert.Equal(new DateOnly(2020, 1, 1).ToString("yyyy-MM-dd"), a.GetProperty("fechaBase").GetString());

        var docs = await c.GetFromJsonAsync<JsonElement>("/me/documentos");
        Assert.Equal(1, docs.GetArrayLength());
        Assert.False(docs[0].TryGetProperty("referenciaObjeto", out _));
    }

    [Fact]
    public async Task Usuario_sin_persona_ligada_recibe_409_en_todas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mel-nolig");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@mel-nolig.test", null), inst);
        foreach (var ruta in Rutas)
            Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync(ruta)).StatusCode);
    }

    [Fact]
    public async Task Documentos_excluye_confidencial_y_reservado()
    {
        var (_, _, _, c) = await Entorno("mel-doc", "Eva");
        var docs = await c.GetFromJsonAsync<JsonElement>("/me/documentos");
        var niveles = docs.EnumerateArray().Select(x => x.GetProperty("confidencialidad").GetString()).ToList();
        Assert.Equal(["normal"], niveles);
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var (_, _, pa, ca) = await Entorno("mel-isoA", "Aida");
        var (_, _, pb, cb) = await Entorno("mel-isoB", "Beto");

        Assert.Equal(pa, (await ca.GetFromJsonAsync<JsonElement>("/me/persona")).GetProperty("id").GetInt64());
        Assert.Equal(pb, (await cb.GetFromJsonAsync<JsonElement>("/me/persona")).GetProperty("id").GetInt64());
        var n = await ca.GetStringAsync("/me/nombramientos");
        Assert.Contains("Puesto-Aida", n);
        Assert.DoesNotContain("Puesto-Beto", n);
        var docs = await ca.GetStringAsync("/me/documentos");
        Assert.DoesNotContain("Beto", docs);
        Assert.DoesNotContain("Beto", await ca.GetStringAsync("/me/expediente"));
    }
}
