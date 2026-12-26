using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 3: ajustes a atestados (financiamiento, especialidad, origen licenciatura), jornada con proporcion y tipo documental.</summary>
public class AjustesAtestadosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string MigracionPrevia = "20261226015101_Inc27CarreraReglas";

    [Fact]
    public async Task Financiamiento_false_migra_a_sin_declarar()
    {
        // Contenedor propio: se migra hasta ANTES de Inc27AjustesAtestados, se siembran filas con el bool historico y se aplica la migracion.
        await using var contenedor = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await contenedor.StartAsync();
        var opciones = new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(contenedor.GetConnectionString()).Options;
        await using var db = new Gente360DbContext(opciones);
        var migrador = db.GetService<IMigrator>();
        await migrador.MigrateAsync(MigracionPrevia);

        var inst = new Institucion { Codigo = "fin-mig", Nombre = "x", Tipo = TipoInstitucion.Publico, PaqueteNormativo = "x" };
        db.Instituciones.Add(inst);
        await db.SaveChangesAsync();
        var p = new Persona
        {
            InstitucionId = inst.Id, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "1",
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        foreach (var (nombre, bandera) in new[] { ("Curso A", "true"), ("Curso B", "false") })
        {
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO capacitacion (institucion_id, persona_id, estado_verificacion, fecha_creacion, nombre, modalidad, horas, fecha_inicio, financiamiento_institucional) " +
                $"VALUES ({inst.Id}, {p.Id}, 'Pendiente', now(), '{nombre}', 'Asistencia', 10, '2024-01-01', {bandera})");
        }

        await migrador.MigrateAsync();

        await using var cn = new NpgsqlConnection(contenedor.GetConnectionString());
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT nombre, financiamiento FROM capacitacion ORDER BY nombre", cn);
        await using var r = await cmd.ExecuteReaderAsync();
        var filas = new Dictionary<string, string>();
        while (await r.ReadAsync()) filas[r.GetString(0)] = r.GetString(1);
        Assert.Equal("InstitucionPublica", filas["Curso A"]);
        Assert.Equal("SinDeclarar", filas["Curso B"]);
    }

    [Fact]
    public async Task NivelAcademico_incluye_Especialidad_entre_licenciatura_y_maestria()
    {
        await using var db = new DatosTenant(pg).Admin();
        var niveles = await db.NivelesAcademicos.AsNoTracking().OrderBy(n => n.Orden).ToListAsync();
        var nombres = niveles.Select(n => n.Nombre).ToList();
        var i = nombres.IndexOf("Especialidad");
        Assert.True(i > 0);
        Assert.Equal("Licenciatura", nombres[i - 1]);
        Assert.Equal("Maestr\u00eda", nombres[i + 1]);
        Assert.Equal(niveles.Count, niveles.Select(n => n.Orden).Distinct().Count());
        Assert.Equal("Doctorado", nombres[^1]);
    }

    [Fact]
    public async Task Jornada_catalogo_aislado_por_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("jor-a");
        var b = await d.Institucion("jor-b");
        await using (var db = d.Admin())
        {
            db.Jornadas.Add(new Jornada { InstitucionId = a, Nombre = "Medio tiempo", Codigo = "MT", Proporcion = 0.5m });
            db.Jornadas.Add(new Jornada { InstitucionId = b, Nombre = "Tiempo completo", Codigo = "TC", Proporcion = 1m });
            await db.SaveChangesAsync();
        }
        foreach (var (inst, esperado) in new[] { (a, 0.5m), (b, 1m) })
        {
            await using var cn = new NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
            { set.Parameters.AddWithValue("i", inst.ToString()); await set.ExecuteScalarAsync(); }
            await using var cmd = new NpgsqlCommand("SELECT count(*)::int, min(proporcion) FROM jornada", cn);
            await using var r = await cmd.ExecuteReaderAsync();
            await r.ReadAsync();
            Assert.Equal(1, r.GetInt32(0));
            Assert.Equal(esperado, r.GetDecimal(1));
        }
        // La proporcion fuera de 0..1 se rechaza.
        await using var db2 = d.Admin();
        db2.Jornadas.Add(new Jornada { InstitucionId = a, Nombre = "Mala", Codigo = "XX", Proporcion = 1.5m });
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task TipoDocumental_comprobante_pago_idempotente()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("td-comp");
        var ctx = new ContextoPrueba { InstitucionId = inst };
        await using var db = pg.CrearContextoApp(ctx);
        var id1 = await TiposDocumentalesCarrera.AsegurarComprobantePagoAsync(db, inst);
        var id2 = await TiposDocumentalesCarrera.AsegurarComprobantePagoAsync(db, inst);
        Assert.Equal(id1, id2);
        await using var admin = d.Admin();
        Assert.Equal(1, await admin.TiposDocumentales.CountAsync(t => t.InstitucionId == inst && t.Codigo == "comprobante-pago"));
    }
}
