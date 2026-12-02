using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Esquema de plazas (Inc 11): indice unico (institucion_id, numero), ocupacion exclusiva del
/// nombramiento por plaza (EXCLUDE gist) y la siembra de permisos. Se verifica contra la base
/// real (Testcontainers) con INSERT directos porque las restricciones viven en PostgreSQL.
/// </summary>
public class PlazaEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> SembrarPlaza(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        await db.Database.ExecuteSqlAsync(
            $@"INSERT INTO plaza (institucion_id, numero, clase, jornada, condicion, estado, fecha_creacion)
               VALUES ({inst}, {numero}, 'Profesional 1', 'Completa', 'Propiedad', 'Activa', now())");
        return await db.Database
            .SqlQuery<long>($@"SELECT id AS ""Value"" FROM plaza WHERE institucion_id = {inst} AND numero = {numero}")
            .SingleAsync();
    }

    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "pl-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static Task InsertarNombramiento(Gente360DbContext db, long inst, long personaId, long plazaId, DateOnly desde, DateOnly hasta) =>
        db.Database.ExecuteSqlAsync(
            $@"INSERT INTO nombramiento (institucion_id, persona_id, puesto, clase, jornada, condicion, vigencia_desde, vigencia_hasta, plaza_id, fecha_creacion)
               VALUES ({inst}, {personaId}, 'Profesional', 'P1', 'Completa', 'Propiedad', {desde}, {hasta}, {plazaId}, now())");

    [Fact]
    public async Task Dos_plazas_con_el_mismo_numero_en_la_institucion_violan_el_indice_unico()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plaza-ux");
        await SembrarPlaza(d, inst, "P-0001");

        await using var db = d.Admin();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync(
            $@"INSERT INTO plaza (institucion_id, numero, clase, jornada, condicion, estado, fecha_creacion)
               VALUES ({inst}, 'P-0001', 'Profesional 1', 'Completa', 'Propiedad', 'Activa', now())"));
        Assert.Contains("23505", ex.ToString());
    }

    [Fact]
    public async Task Dos_nombramientos_con_la_misma_plaza_y_rangos_solapados_violan_la_exclusion()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plaza-ex");
        var plaza = await SembrarPlaza(d, inst, "P-EX-1");
        // Personas distintas para que no dispare la exclusion por persona (ex_nombramiento_sin_solape).
        var p1 = await SembrarPersona(d, inst, "ex1");
        var p2 = await SembrarPersona(d, inst, "ex2");

        await using var db = d.Admin();
        await InsertarNombramiento(db, inst, p1, plaza, new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 1));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() =>
            InsertarNombramiento(db, inst, p2, plaza, new DateOnly(2026, 3, 1), new DateOnly(2026, 9, 1)));
        Assert.Contains("ex_nombramiento_plaza_ocupacion", ex.ToString());
        Assert.Contains("23P01", ex.ToString());
    }

    [Fact]
    public async Task Existen_los_permisos_de_plazas()
    {
        await using var admin = new DatosTenant(pg).Admin();
        Assert.True(await admin.Permisos.AnyAsync(p => p.Recurso == "plazas" && p.Accion == "ver"));
        Assert.True(await admin.Permisos.AnyAsync(p => p.Recurso == "plazas" && p.Accion == "gestionar"));
    }
}
