using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class DocumentosIngresoEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> NuevaPersona(DatosTenant d, long inst, string num)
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

    private static DocumentoIngreso Nuevo(long inst, long persona) => new()
    {
        InstitucionId = inst, PersonaId = persona, Tipo = TipoDocumentoIngreso.HojaDelincuencia,
        FechaEmision = new DateOnly(2026, 1, 1), FechaVencimiento = new DateOnly(2027, 1, 1),
        Estado = EstadoDocumentoIngreso.Registrado, RegistradoPor = 1, FechaRegistro = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Insert_y_aislamiento_por_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("di-a");
        var b = await d.Institucion("di-b");
        var pA = await NuevaPersona(d, a, "di-1");

        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            db.DocumentosIngreso.Add(Nuevo(a, pA));
            await db.SaveChangesAsync();
        }
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
            Assert.Equal(1, await db.DocumentosIngreso.CountAsync());
        await using (var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
            Assert.Equal(0, await db.DocumentosIngreso.CountAsync());
    }

    [Fact]
    public async Task Persona_inexistente_viola_la_fk_compuesta()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("di-fk");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a });
        db.DocumentosIngreso.Add(Nuevo(a, 999999));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
