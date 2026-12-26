using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class MisAtestadosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static object Cap(string nombre = "Seguridad de la informaci\u00f3n") => new
    {
        nombre, entidadOrganizadora = "INA", modalidad = "Aprovechamiento", horas = 8, fechaInicio = "2024-03-01",
        fechaFin = "2024-03-05", areaTematica = "Seguridad", financiamiento = "InstitucionPublica", certificado = "CERT-1",
    };

    private static Persona NuevaPersona(long inst, string cedula, string nombre) => new()
    {
        InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula,
        Nombre = nombre, PrimerApellido = "Mora", Estado = EstadoPersona.Activo,
        FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2019, 3, 3),
        ContactosEmergenciaJson = "[]", BeneficiariosJson = "[]", CamposAdicionalesJson = "{}", FechaCreacion = DateTimeOffset.UtcNow,
    };

    private async Task<(DatosTenant D, long Inst, long Persona, long Usuario, HttpClient C)> Entorno(string codigo, string nombre = "Ana")
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long persona;
        await using (var db = d.Admin())
        {
            var p = NuevaPersona(inst, "ma-" + codigo, nombre);
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;
        }
        var u = await d.UsuarioPoblacion(inst, $"{nombre}@{codigo}.test", persona);
        return (d, inst, persona, u, d.Cliente(u, inst));
    }

    private static async Task<long> Alta(HttpClient c, string nombre = "Seguridad de la informaci\u00f3n")
    {
        var r = await c.PostAsJsonAsync("/me/atestados/capacitaciones", Cap(nombre));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private static async Task Poner(DatosTenant d, long id, EstadoVerificacion estado, string? obs = null)
    {
        await using var db = d.Admin();
        var x = await db.Capacitaciones.SingleAsync(a => a.Id == id);
        x.EstadoVerificacion = estado; x.Observacion = obs;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Alta_propia_nace_pendiente_con_creador_y_persona()
    {
        var (d, _, persona, usuario, c) = await Entorno("ma-alta");
        var r = await c.PostAsJsonAsync("/me/atestados/capacitaciones", Cap());
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Pendiente", j.GetProperty("estadoVerificacion").GetString());
        await using var db = d.Admin();
        var x = await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == j.GetProperty("id").GetInt64());
        Assert.Equal(persona, x.PersonaId);
        Assert.Equal(usuario, x.CreadoPor);
        Assert.Equal(EstadoVerificacion.Pendiente, x.EstadoVerificacion);
    }

    [Fact]
    public async Task Alta_con_datos_invalidos_devuelve_400_y_tipo_desconocido_404()
    {
        var (_, _, _, _, c) = await Entorno("ma-inv");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/me/atestados/capacitaciones", new { nombre = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync("/me/atestados/zzz", Cap())).StatusCode);
    }

    [Fact]
    public async Task Lista_los_propios_con_estado_y_observacion()
    {
        var (d, _, _, _, c) = await Entorno("ma-lista");
        var id = await Alta(c);
        await Poner(d, id, EstadoVerificacion.RequiereSubsanacion, "Falta el certificado");
        var j = await c.GetFromJsonAsync<JsonElement>("/me/atestados");
        var fila = j.GetProperty("capacitaciones").EnumerateArray().Single();
        Assert.Equal("RequiereSubsanacion", fila.GetProperty("estadoVerificacion").GetString());
        Assert.Equal("Falta el certificado", fila.GetProperty("observacion").GetString());
        foreach (var k in new[] { "grados", "certificaciones", "experiencias", "idiomas" })
            Assert.Empty(j.GetProperty(k).EnumerateArray());
    }

    [Fact]
    public async Task Edita_el_propio_en_subsanacion_y_reenvia_a_pendiente()
    {
        var (d, _, _, _, c) = await Entorno("ma-edit");
        var id = await Alta(c);
        await Poner(d, id, EstadoVerificacion.RequiereSubsanacion, "Corregir nombre");

        var put = await c.PutAsJsonAsync($"/me/atestados/capacitaciones/{id}", Cap("Nombre corregido"));
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        await using (var db = d.Admin())
        {
            var x = await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id);
            Assert.Equal("Nombre corregido", x.Nombre);
            Assert.Equal(EstadoVerificacion.RequiereSubsanacion, x.EstadoVerificacion);
        }

        var re = await c.PostAsync($"/me/atestados/capacitaciones/{id}/reenviar", null);
        Assert.Equal(HttpStatusCode.NoContent, re.StatusCode);
        await using var db2 = d.Admin();
        var y = await db2.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id);
        Assert.Equal(EstadoVerificacion.Pendiente, y.EstadoVerificacion);
        Assert.Null(y.Observacion);
    }

    [Theory]
    [InlineData(EstadoVerificacion.Pendiente)]
    [InlineData(EstadoVerificacion.EnRevision)]
    [InlineData(EstadoVerificacion.Verificado)]
    [InlineData(EstadoVerificacion.Rechazado)]
    public async Task Editar_o_reenviar_fuera_de_subsanacion_da_409(EstadoVerificacion estado)
    {
        var (d, _, _, _, c) = await Entorno("ma-409-" + estado.ToString().ToLowerInvariant());
        var id = await Alta(c);
        await Poner(d, id, estado);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"/me/atestados/capacitaciones/{id}", Cap("X"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/me/atestados/capacitaciones/{id}/reenviar", null)).StatusCode);
    }

    [Fact]
    public async Task No_toca_atestado_de_otra_persona_ni_uno_que_no_creo()
    {
        var (d, inst, persona, _, c) = await Entorno("ma-ajeno", "Ana");
        long otraPersona;
        await using (var db = d.Admin())
        {
            var p = NuevaPersona(inst, "ma-otra", "Otra");
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            otraPersona = p.Id;
        }
        var uOtra = await d.UsuarioPoblacion(inst, "otra@ma-ajeno.test", otraPersona);
        var idAjeno = await Alta(d.Cliente(uOtra, inst));
        await Poner(d, idAjeno, EstadoVerificacion.RequiereSubsanacion);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync($"/me/atestados/capacitaciones/{idAjeno}", Cap("Hack"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/me/atestados/capacitaciones/{idAjeno}/reenviar", null)).StatusCode);

        // Atestado de MI persona, pero creado por otro usuario (p. ej. RH): tampoco es mio para editar.
        long idRh;
        await using (var db = d.Admin())
        {
            var x = new Capacitacion
            {
                InstitucionId = inst, PersonaId = persona, Nombre = "Creada por RH", Modalidad = ModalidadCapacitacion.Asistencia,
                Horas = 4, FechaInicio = new DateOnly(2024, 1, 1), FechaCreacion = DateTimeOffset.UtcNow, CreadoPor = uOtra,
                EstadoVerificacion = EstadoVerificacion.RequiereSubsanacion,
            };
            db.Capacitaciones.Add(x);
            await db.SaveChangesAsync();
            idRh = x.Id;
        }
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync($"/me/atestados/capacitaciones/{idRh}", Cap("Hack"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/me/atestados/capacitaciones/{idRh}/reenviar", null)).StatusCode);
    }

    [Fact]
    public async Task Usuario_sin_persona_recibe_409()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ma-nolig");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@ma-nolig.test", null), inst);
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync("/me/atestados")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/me/atestados/capacitaciones", Cap())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync("/me/atestados/capacitaciones/1", Cap())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync("/me/atestados/capacitaciones/1/reenviar", null)).StatusCode);
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var (_, _, _, _, a) = await Entorno("ma-isoa", "Ana");
        var (_, _, _, _, b) = await Entorno("ma-isob", "Beto");
        var idA = await Alta(a);
        Assert.Empty((await b.GetFromJsonAsync<JsonElement>("/me/atestados")).GetProperty("capacitaciones").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsJsonAsync($"/me/atestados/capacitaciones/{idA}", Cap("X"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsync($"/me/atestados/capacitaciones/{idA}/reenviar", null)).StatusCode);
        Assert.Single((await a.GetFromJsonAsync<JsonElement>("/me/atestados")).GetProperty("capacitaciones").EnumerateArray());
    }
}
