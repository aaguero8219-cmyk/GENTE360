using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Actualizaciones;
using Gente360.Infraestructura.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class DependientesActualizacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string num)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = num,
            Nombre = "Ana", PrimerApellido = "Mora", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static DependienteFamiliar Dep(long inst, long persona, string nombre, string num) => new()
    {
        InstitucionId = inst, PersonaId = persona, Nombre = nombre, TipoIdentificacion = "Cedula", NumeroIdentificacion = num,
        Parentesco = Parentesco.Hijo, EsCargaFamiliar = true,
    };

    [Fact]
    public async Task Aprobar_solicitud_aplica_campos_simples()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dpa-simple");
        var id = await SembrarPersona(d, inst, "dpa-1");
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            var cambios = new CambiosDatos(null, null, null, null, null, null, null, null,
                EstadoCivil.Casado, "Costarricense", Sexo.Femenino, new[]
                {
                    new DependienteDatos("Luis", "Cedula", "1-1", Parentesco.Hijo, null, true, false),
                });
            await new PersonaRepositorio(db).ActualizarDatosAsync(inst, id, cambios, 5);
        }
        await using var admin = d.Admin();
        var p = await admin.Personas.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal("casado", p.EstadoCivil);
        Assert.Equal("Costarricense", p.Nacionalidad);
        Assert.Equal("femenino", p.Sexo);
        var deps = await admin.DependientesFamiliares.Where(x => x.PersonaId == id && x.Activo).ToListAsync();
        Assert.Single(deps);
        Assert.Equal("Luis", deps[0].Nombre);
    }

    [Fact]
    public async Task Reemplazar_dependientes_hace_baja_logica()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dpa-baja");
        var id = await SembrarPersona(d, inst, "dpa-2");
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await new DependienteFamiliarRepositorio(db).ReemplazarConjuntoAsync(inst, id,
                [Dep(inst, id, "A", "1"), Dep(inst, id, "B", "2")], 5);
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await new DependienteFamiliarRepositorio(db).ReemplazarConjuntoAsync(inst, id, [Dep(inst, id, "C", "3")], 5);

        await using var admin = d.Admin();
        var todos = await admin.DependientesFamiliares.AsNoTracking().Where(x => x.PersonaId == id).ToListAsync();
        Assert.Equal(3, todos.Count);
        Assert.Single(todos, x => x.Activo);
        Assert.Equal("C", todos.Single(x => x.Activo).Nombre);
        Assert.All(todos.Where(x => !x.Activo), x => Assert.NotNull(x.FechaBaja));
        Assert.Contains(await admin.Bitacora.Where(b => b.InstitucionId == inst).ToListAsync(), b => b.Accion == "dependientes_actualizados");

        await using var db3 = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var activos = await new DependienteFamiliarRepositorio(db3).ListarActivosAsync(inst, id);
        Assert.Single(activos);
    }

    [Fact]
    public async Task Reemplazo_con_lista_vacia_da_de_baja_todos()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dpa-vacio");
        var id = await SembrarPersona(d, inst, "dpa-3");
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await new DependienteFamiliarRepositorio(db).ReemplazarConjuntoAsync(inst, id, [Dep(inst, id, "A", "1")], 5);
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
            await new DependienteFamiliarRepositorio(db).ReemplazarConjuntoAsync(inst, id, [], 5);

        await using var admin = d.Admin();
        var todos = await admin.DependientesFamiliares.AsNoTracking().Where(x => x.PersonaId == id).ToListAsync();
        Assert.Single(todos);
        Assert.False(todos[0].Activo);
        Assert.NotNull(todos[0].FechaBaja);
    }
}
