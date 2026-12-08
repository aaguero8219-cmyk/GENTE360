using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// Esquema de horas extra (Inc 16): las tablas del tenant existen con RLS y el rol de la app solo ve
/// las filas de su institucion (solicitud_hora_extra y parametros_hora_extra), y los permisos estan sembrados.
/// </summary>
public class HorasExtraEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "he-" + numero,
            Nombre = "N" + numero, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<int> ContarComoApp(string cadenaApp, long inst, string tabla)
    {
        await using var cn = new NpgsqlConnection(cadenaApp);
        await cn.OpenAsync();
        await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
        {
            set.Parameters.AddWithValue("i", inst.ToString());
            await set.ExecuteScalarAsync();
        }
        await using var cmd = new NpgsqlCommand($"SELECT count(*)::int FROM {tabla}", cn);
        return (int)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Solicitud_y_parametros_se_aislan_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("he-a");
        var b = await d.Institucion("he-b");
        var pa = await SembrarPersona(d, a, "a1");
        var pb = await SembrarPersona(d, b, "b1");

        await using (var db = d.Admin())
        {
            foreach (var (inst, persona) in new[] { (a, pa), (b, pb) })
            {
                await db.Database.ExecuteSqlAsync(
                    $@"INSERT INTO solicitud_hora_extra
                       (institucion_id, persona_id, proponente_persona_id, justificacion, estado, nivel_actual,
                        total_horas, costo_estimado_total, salario_base_snapshot, divisor_snapshot, fecha_creacion)
                       VALUES ({inst}, {persona}, {persona}, 'x', 'EnAprobacion', 1, 2, 100, 240000, 240, now())");
                await db.Database.ExecuteSqlAsync(
                    $@"INSERT INTO parametros_hora_extra
                       (institucion_id, divisor_horas, factor_ordinaria, factor_feriado_descanso, tope_horas_dia)
                       VALUES ({inst}, 240, 1.5, 2.0, 12)");
            }
        }

        foreach (var tabla in new[] { "solicitud_hora_extra", "parametros_hora_extra" })
        {
            Assert.Equal(1, await ContarComoApp(pg.CadenaApp, a, tabla));
            Assert.Equal(1, await ContarComoApp(pg.CadenaApp, b, tabla));
        }
    }

    [Fact]
    public async Task Los_permisos_horas_extra_estan_en_el_catalogo()
    {
        await using var db = new DatosTenant(pg).Admin();
        var n = await db.Database
            .SqlQuery<int>($@"SELECT COUNT(*)::int AS ""Value"" FROM permiso WHERE recurso = 'horas-extra' AND accion IN ('configurar','ver')")
            .SingleAsync();
        Assert.Equal(2, n);
    }
}
