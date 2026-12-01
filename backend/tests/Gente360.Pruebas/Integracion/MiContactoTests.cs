using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class MiContactoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient C)> Entorno(string codigo, string nombre)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long persona;
        await using (var db = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "mc-" + codigo,
                Nombre = nombre, PrimerApellido = "Mora", SegundoApellido = "Rojas", FechaNacimiento = new DateOnly(1990, 5, 6),
                Correo = "viejo@x.test", Telefono = "1111", Direccion = "Vieja", Estado = EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2019, 3, 3),
                ContactosEmergenciaJson = "[{\"nombre\":\"Luis\"}]", BeneficiariosJson = "[]",
                CamposAdicionalesJson = "{\"k\":\"v\"}", FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;
        }
        var u = await d.UsuarioPoblacion(inst, $"{nombre}@{codigo}.test", persona);
        return (d, inst, persona, d.Cliente(u, inst));
    }

    [Fact]
    public async Task Actualiza_solo_contacto_y_deja_intacto_lo_demas()
    {
        var (d, _, persona, c) = await Entorno("mc-ok", "Ana");
        Persona antes;
        await using (var db = d.Admin()) antes = await db.Personas.AsNoTracking().SingleAsync(p => p.Id == persona);

        var r = await c.PutAsJsonAsync("/me/persona/contacto", new { correo = " nuevo@x.test ", telefono = "2222-3333", direccion = "Nueva 123" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("nuevo@x.test", j.GetProperty("correo").GetString());
        Assert.Equal("2222-3333", j.GetProperty("telefono").GetString());

        await using var db2 = d.Admin();
        var des = await db2.Personas.AsNoTracking().SingleAsync(p => p.Id == persona);
        Assert.Equal("nuevo@x.test", des.Correo);
        Assert.Equal("2222-3333", des.Telefono);
        Assert.Equal("Nueva 123", des.Direccion);
        Assert.Equal(antes.Nombre, des.Nombre);
        Assert.Equal(antes.PrimerApellido, des.PrimerApellido);
        Assert.Equal(antes.SegundoApellido, des.SegundoApellido);
        Assert.Equal(antes.FechaNacimiento, des.FechaNacimiento);
        Assert.Equal(antes.TipoIdentificacion, des.TipoIdentificacion);
        Assert.Equal(antes.NumeroIdentificacion, des.NumeroIdentificacion);
        Assert.Equal(antes.UnidadId, des.UnidadId);
        Assert.Equal(antes.ProgramaVacacionesId, des.ProgramaVacacionesId);
        Assert.Equal(antes.Estado, des.Estado);
        Assert.Equal(antes.FechaIngreso, des.FechaIngreso);
        Assert.Equal(antes.FechaBaseAntiguedad, des.FechaBaseAntiguedad);
        Assert.Equal(antes.ContactosEmergenciaJson, des.ContactosEmergenciaJson);
        Assert.Equal(antes.BeneficiariosJson, des.BeneficiariosJson);
        Assert.Equal(antes.CamposAdicionalesJson, des.CamposAdicionalesJson);
    }

    [Fact]
    public async Task Blancos_se_guardan_como_nulos()
    {
        var (d, _, persona, c) = await Entorno("mc-null", "Eva");
        var r = await c.PutAsJsonAsync("/me/persona/contacto", new { correo = "  ", telefono = (string?)null, direccion = "" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = d.Admin();
        var p = await db.Personas.AsNoTracking().SingleAsync(x => x.Id == persona);
        Assert.Null(p.Correo);
        Assert.Null(p.Telefono);
        Assert.Null(p.Direccion);
    }

    [Theory]
    [InlineData("no-es-correo", null, null)]
    [InlineData(null, "123456789012345678901234567890123456789012", null)]
    [InlineData(null, null, "DIRLARGA")]
    public async Task Validacion_devuelve_400_y_no_cambia_nada(string? correo, string? tel, string? dir)
    {
        var (d, _, persona, c) = await Entorno("mc-val-" + Guid.NewGuid().ToString("N")[..8], "Ivo");
        if (dir == "DIRLARGA") dir = new string('d', 301);
        var r = await c.PutAsJsonAsync("/me/persona/contacto", new { correo, telefono = tel, direccion = dir });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var msg = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;
        Assert.Matches("v\u00e1lido|tel\u00e9fono|direcci\u00f3n", msg);
        Assert.DoesNotContain("00e", msg);
        await using var db = d.Admin();
        Assert.Equal("viejo@x.test", (await db.Personas.AsNoTracking().SingleAsync(x => x.Id == persona)).Correo);
    }

    [Fact]
    public async Task Usuario_sin_persona_recibe_409()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mc-nolig");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@mc-nolig.test", null), inst);
        var r = await c.PutAsJsonAsync("/me/persona/contacto", new { correo = "a@b.co" });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Escribe_bitacora_y_no_toca_a_otra_persona()
    {
        var (d, inst, persona, c) = await Entorno("mc-bit", "Lia");
        var (_, _, otra, _) = await Entorno("mc-bit2", "Otro");
        var r = await c.PutAsJsonAsync("/me/persona/contacto", new { correo = "lia@x.test", telefono = "9", direccion = "D" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db = d.Admin();
        var b = await db.Bitacora.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.Accion == "persona_contacto_actualizado").ToListAsync();
        Assert.Equal(persona.ToString(), Assert.Single(b).EntidadId);
        // Aislamiento estructural: el endpoint no acepta id; la otra persona queda como estaba.
        Assert.Equal("viejo@x.test", (await db.Personas.AsNoTracking().SingleAsync(x => x.Id == otra)).Correo);
    }
}
