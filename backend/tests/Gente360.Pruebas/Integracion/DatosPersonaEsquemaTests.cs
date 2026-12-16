using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class DatosPersonaEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string num)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = num,
            Nombre = "Ana", PrimerApellido = "Mora", FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    [Fact]
    public async Task Persona_persiste_estado_civil_nacionalidad_sexo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dp-col");
        var id = await SembrarPersona(d, inst, "dp-1");
        await using (var db = d.Admin())
        {
            var p = await db.Personas.SingleAsync(x => x.Id == id);
            p.EstadoCivil = EstadoCivil.Casado; p.Nacionalidad = "Costarricense"; p.Sexo = Sexo.Femenino;
            await db.SaveChangesAsync();
        }
        await using (var db = d.Admin())
        {
            var p = await db.Personas.AsNoTracking().SingleAsync(x => x.Id == id);
            Assert.Equal("casado", p.EstadoCivil);
            Assert.Equal("Costarricense", p.Nacionalidad);
            Assert.Equal("femenino", p.Sexo);
        }
    }

    [Fact]
    public async Task Dependiente_y_condicion_se_insertan_y_leen_bajo_rls()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dp-rls");
        var id = await SembrarPersona(d, inst, "dp-2");
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            db.DependientesFamiliares.Add(new DependienteFamiliar
            {
                InstitucionId = inst, PersonaId = id, Nombre = "Luis", TipoIdentificacion = "Cedula", NumeroIdentificacion = "9-9",
                Parentesco = Parentesco.Hijo, EsCargaFamiliar = true, FechaCreacion = DateTimeOffset.UtcNow,
            });
            db.CondicionesDiscapacidad.Add(new CondicionDiscapacidad
            {
                InstitucionId = inst, PersonaId = id, TieneDiscapacidad = true, Tipo = TipoDiscapacidad.Visual,
                FechaRegistro = DateTimeOffset.UtcNow, FechaActualizacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst }))
        {
            Assert.Equal("Luis", (await db.DependientesFamiliares.SingleAsync(x => x.PersonaId == id)).Nombre);
            Assert.Equal("visual", (await db.CondicionesDiscapacidad.SingleAsync(x => x.PersonaId == id)).Tipo);
        }
    }

    [Fact]
    public async Task Tablas_nuevas_aisladas_por_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("dp-iso-a");
        var b = await d.Institucion("dp-iso-b");
        var id = await SembrarPersona(d, a, "dp-3");
        await using (var db = d.Admin())
        {
            db.DependientesFamiliares.Add(new DependienteFamiliar
            {
                InstitucionId = a, PersonaId = id, Nombre = "Eva", TipoIdentificacion = "Cedula", NumeroIdentificacion = "8-8",
                Parentesco = Parentesco.Conyuge, FechaCreacion = DateTimeOffset.UtcNow,
            });
            db.CondicionesDiscapacidad.Add(new CondicionDiscapacidad
            {
                InstitucionId = a, PersonaId = id, FechaRegistro = DateTimeOffset.UtcNow, FechaActualizacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
        {
            Assert.Empty(await dbB.DependientesFamiliares.ToListAsync());
            Assert.Empty(await dbB.CondicionesDiscapacidad.ToListAsync());
        }
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            Assert.Single(await dbA.DependientesFamiliares.ToListAsync());
            Assert.Single(await dbA.CondicionesDiscapacidad.ToListAsync());
        }
    }
}
