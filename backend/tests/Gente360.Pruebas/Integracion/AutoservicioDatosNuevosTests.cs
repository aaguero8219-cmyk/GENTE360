using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Inc 18: el autoservicio valida los datos nuevos y los fotografia en "valores anteriores".</summary>
public class AutoservicioDatosNuevosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient C)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long persona;
        await using (var db = d.Admin())
        {
            var p = new Persona
            {
                InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = codigo,
                Nombre = "Ana", PrimerApellido = "Mora", Estado = EstadoPersona.Activo,
                EstadoCivil = "soltero", Nacionalidad = "Costarricense", Sexo = "femenino",
                FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;
            db.DependientesFamiliares.Add(new DependienteFamiliar
            {
                InstitucionId = inst, PersonaId = persona, Nombre = "Luis", TipoIdentificacion = "Cedula",
                NumeroIdentificacion = "1-1", Parentesco = Parentesco.Hijo, EsCargaFamiliar = true, FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var u = await d.UsuarioPoblacion(inst, "yo@" + codigo + ".test", persona);
        return (d, inst, persona, d.Cliente(u, inst));
    }

    [Fact]
    public async Task Solicitud_valida_campos_nuevos()
    {
        var (_, _, _, c) = await Entorno("adn-valida");
        Task<HttpResponseMessage> Post(object cambios) => c.PostAsJsonAsync("/me/actualizaciones", new { cambios, justificacion = "x" });

        Assert.Equal((HttpStatusCode)422, (await Post(new { estadoCivil = "marciano" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await Post(new { sexo = "otro" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await Post(new { nacionalidad = new string('x', 61) })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await Post(new
        {
            dependientes = new[] { new { nombre = "Pedro", tipoIdentificacion = "Cedula", numeroIdentificacion = "9", parentesco = "tio", esCargaFamiliar = false, tieneDiscapacidad = false } },
        })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await Post(new
        {
            dependientes = new[] { new { nombre = "", tipoIdentificacion = "Cedula", numeroIdentificacion = "9", parentesco = "hijo", esCargaFamiliar = false, tieneDiscapacidad = false } },
        })).StatusCode);

        var ok = await Post(new
        {
            estadoCivil = "casado", nacionalidad = "Costarricense", sexo = "femenino",
            dependientes = new[] { new { nombre = "Pedro", tipoIdentificacion = "Cedula", numeroIdentificacion = "9", parentesco = "hijo", esCargaFamiliar = true, tieneDiscapacidad = false } },
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Snapshot_incluye_campos_nuevos_y_dependientes()
    {
        var (_, _, _, c) = await Entorno("adn-snap");
        var r = await c.PostAsJsonAsync("/me/actualizaciones", new { cambios = new { estadoCivil = "casado" }, justificacion = "x" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var a = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("valoresAnteriores");
        Assert.Equal("soltero", a.GetProperty("EstadoCivil").GetString());
        Assert.Equal("Costarricense", a.GetProperty("Nacionalidad").GetString());
        Assert.Equal("femenino", a.GetProperty("Sexo").GetString());
        var deps = a.GetProperty("Dependientes");
        Assert.Equal(1, deps.GetArrayLength());
        Assert.Equal("Luis", deps[0].GetProperty("Nombre").GetString());
        Assert.Equal("hijo", deps[0].GetProperty("Parentesco").GetString());
    }
}
