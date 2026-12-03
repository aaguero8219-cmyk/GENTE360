using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Esquema de actualizacion de datos (Inc 13): la tabla existe con RLS habilitada (tabla del
/// tenant); el indice parcial unico ux_actualizacion_pendiente garantiza una sola solicitud
/// 'Solicitada' por persona (y permite otras en estado distinto); y el permiso
/// 'actualizacion.aprobar' quedo en el catalogo. Se verifica contra la base real (Testcontainers)
/// con INSERT directos porque las restricciones viven en PostgreSQL.
/// </summary>
public class ActualizacionEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "ac-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static Task InsertarSolicitud(Gente360DbContext db, long inst, long persona, string estado) =>
        db.Database.ExecuteSqlAsync(
            $@"INSERT INTO solicitud_actualizacion_datos
               (institucion_id, persona_id, cambios_json, valores_anteriores_json, estado, solicitado_por, fecha_creacion)
               VALUES ({inst}, {persona}, '{{}}', '{{}}', {estado}, 1, now())");

    [Fact]
    public async Task La_tabla_existe()
    {
        await using var db = new DatosTenant(pg).Admin();
        var existe = await db.Database
            .SqlQuery<bool>($@"SELECT EXISTS (SELECT 1 FROM pg_class WHERE relname = 'solicitud_actualizacion_datos' AND relkind = 'r') AS ""Value""")
            .SingleAsync();
        Assert.True(existe);
    }

    [Fact]
    public async Task La_tabla_tiene_rls_habilitada()
    {
        await using var db = new DatosTenant(pg).Admin();
        var rls = await db.Database
            .SqlQuery<bool>($@"SELECT relrowsecurity AS ""Value"" FROM pg_class WHERE relname = 'solicitud_actualizacion_datos'")
            .SingleAsync();
        Assert.True(rls);
    }

    [Fact]
    public async Task El_indice_parcial_unico_existe()
    {
        await using var db = new DatosTenant(pg).Admin();
        var existe = await db.Database
            .SqlQuery<bool>($@"SELECT EXISTS (SELECT 1 FROM pg_indexes WHERE indexname = 'ux_actualizacion_pendiente') AS ""Value""")
            .SingleAsync();
        Assert.True(existe);
    }

    [Fact]
    public async Task Dos_solicitudes_pendientes_para_la_misma_persona_violan_el_indice_parcial()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-ux");
        var persona = await SembrarPersona(d, inst, "ux1");

        await using var db = d.Admin();
        await InsertarSolicitud(db, inst, persona, "Solicitada");

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => InsertarSolicitud(db, inst, persona, "Solicitada"));
        Assert.Contains("23505", ex.ToString());
    }

    [Fact]
    public async Task Una_segunda_solicitud_en_otro_estado_para_la_misma_persona_se_permite()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("act-otro");
        var persona = await SembrarPersona(d, inst, "otro1");

        await using var db = d.Admin();
        await InsertarSolicitud(db, inst, persona, "Solicitada");
        // El indice parcial solo cubre 'Solicitada'; una 'Aprobada' para la misma persona no colisiona.
        await InsertarSolicitud(db, inst, persona, "Aprobada");

        var total = await db.Database
            .SqlQuery<int>($@"SELECT COUNT(*)::int AS ""Value"" FROM solicitud_actualizacion_datos WHERE institucion_id = {inst} AND persona_id = {persona}")
            .SingleAsync();
        Assert.Equal(2, total);
    }

    [Fact]
    public async Task El_permiso_actualizacion_aprobar_esta_en_el_catalogo()
    {
        await using var db = new DatosTenant(pg).Admin();
        var existe = await db.Database
            .SqlQuery<bool>($@"SELECT EXISTS (SELECT 1 FROM permiso WHERE recurso = 'actualizacion' AND accion = 'aprobar') AS ""Value""")
            .SingleAsync();
        Assert.True(existe);
    }
}
