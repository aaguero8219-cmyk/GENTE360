using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Expediente;

namespace Gente360.Pruebas.Integracion;

/// <summary>Lectura de dependientes activos: RH (personas.ver + alcance) y el propio funcionario (/me/dependientes).</summary>
public class DependientesLecturaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task Sembrar(DatosTenant d, long inst, long persona)
    {
        await using var db = d.Admin();
        DependienteFamiliar Dep(string nombre, string num, bool activo) => new()
        {
            InstitucionId = inst, PersonaId = persona, Nombre = nombre, TipoIdentificacion = "Cedula", NumeroIdentificacion = num,
            Parentesco = Parentesco.Hijo, FechaNacimiento = new DateOnly(2015, 3, 4), EsCargaFamiliar = true, TieneDiscapacidad = nombre == "Luis",
            Activo = activo, FechaBaja = activo ? null : DateTimeOffset.UtcNow,
        };
        db.DependientesFamiliares.AddRange(Dep("Luis", "1-1", true), Dep("Marta", "1-2", true), Dep("Baja", "1-3", false));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Ver_lista_dependientes_activos()
    {
        var (d, inst, rh, p) = await NombramientosTests.Entorno(pg, "dep-lec");
        await Sembrar(d, inst, p);
        var lista = (await rh.GetFromJsonAsync<JsonElement>($"/personas/{p}/dependientes")).EnumerateArray().ToList();
        Assert.Equal(2, lista.Count);
        var luis = lista.Single(x => x.GetProperty("nombre").GetString() == "Luis");
        Assert.Equal("Cedula", luis.GetProperty("tipoIdentificacion").GetString());
        Assert.Equal("1-1", luis.GetProperty("numeroIdentificacion").GetString());
        Assert.Equal("2015-03-04", luis.GetProperty("fechaNacimiento").GetString());
        Assert.True(luis.GetProperty("esCargaFamiliar").GetBoolean());
        Assert.True(luis.GetProperty("tieneDiscapacidad").GetBoolean());
        Assert.True(luis.TryGetProperty("parentesco", out _));
        Assert.DoesNotContain(lista, x => x.GetProperty("nombre").GetString() == "Baja");
    }

    [Fact]
    public async Task Fuera_de_alcance_404()
    {
        var (d, inst, _, p) = await NombramientosTests.Entorno(pg, "dep-alc");
        await Sembrar(d, inst, p);
        await using (var db = d.Admin())
        {
            var u = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = "U-DEP", Nombre = "U-DEP" };
            db.Unidades.Add(u);
            await db.SaveChangesAsync();
            (await db.Personas.FindAsync(p))!.UnidadId = u.Id;
            await db.SaveChangesAsync();
        }
        var limitado = d.Cliente(await d.UsuarioPoblacion(inst, "l@dep-alc.test", null, ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await limitado.GetAsync($"/personas/{p}/dependientes")).StatusCode);
        var sin = d.Cliente(await d.Usuario(inst, "s@dep-alc.test"), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetAsync($"/personas/{p}/dependientes")).StatusCode);
    }

    [Fact]
    public async Task Dueno_ve_los_suyos()
    {
        var (d, inst, _, p) = await NombramientosTests.Entorno(pg, "dep-dueno");
        await Sembrar(d, inst, p);
        var dueno = d.Cliente(await d.UsuarioPoblacion(inst, "d@dep-dueno.test", p), inst);
        var lista = (await dueno.GetFromJsonAsync<JsonElement>("/me/dependientes")).EnumerateArray().ToList();
        Assert.Equal(2, lista.Count);
        Assert.DoesNotContain(lista, x => x.GetProperty("nombre").GetString() == "Baja");
    }
}
