using Gente360.Dominio.Expediente;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Plazas;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>Esquema de la Etapa 2 del Manual de Puestos (Inc 30): sustitucion en plaza, ausencias, manual especifico y RLS.</summary>
public class Etapa2EsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly string[] Tablas = ["ausencia_titular_plaza", "manual_puesto_especifico", "requisito_puesto_especifico"];

    private static async Task<long> Plaza(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = "C", Jornada = "TC", Condicion = Condicion.Propiedad,
            Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string cedula)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static Nombramiento Nomb(long inst, long persona, long plaza, DateOnly desde, DateOnly? hasta, bool sustitucion) => new()
    {
        InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = "C", Jornada = "TC", Condicion = Condicion.Propiedad,
        PlazaId = plaza, VigenciaDesde = desde, VigenciaHasta = hasta, EsSustitucion = sustitucion, FechaCreacion = DateTimeOffset.UtcNow,
    };

    private static async Task<PostgresException?> Guardar(DatosTenant d, params Nombramiento[] filas)
    {
        await using var db = d.Admin();
        db.Nombramientos.AddRange(filas);
        try { await db.SaveChangesAsync(); return null; }
        catch (DbUpdateException ex) { return ex.InnerException as PostgresException; }
    }

    [Fact]
    public async Task Dos_ordinarios_traslapados_en_una_plaza_se_rechazan()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("e2-ord");
        var plaza = await Plaza(d, i, "E2-1");
        var a = await Persona(d, i, "2-0001-0001");
        var b = await Persona(d, i, "2-0001-0002");
        var ex = await Guardar(d, Nomb(i, a, plaza, new DateOnly(2024, 1, 1), null, false), Nomb(i, b, plaza, new DateOnly(2025, 1, 1), null, false));
        Assert.Equal("ex_nombramiento_plaza_ocupacion", ex?.ConstraintName);
    }

    [Fact]
    public async Task Ordinario_y_sustituto_traslapados_se_aceptan()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("e2-sus");
        var plaza = await Plaza(d, i, "E2-2");
        var a = await Persona(d, i, "2-0002-0001");
        var b = await Persona(d, i, "2-0002-0002");
        Assert.Null(await Guardar(d, Nomb(i, a, plaza, new DateOnly(2024, 1, 1), null, false), Nomb(i, b, plaza, new DateOnly(2025, 1, 1), null, true)));
    }

    [Fact]
    public async Task Dos_sustitutos_traslapados_se_rechazan()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("e2-sus2");
        var plaza = await Plaza(d, i, "E2-3");
        var a = await Persona(d, i, "2-0003-0001");
        var b = await Persona(d, i, "2-0003-0002");
        var ex = await Guardar(d, Nomb(i, a, plaza, new DateOnly(2025, 1, 1), null, true), Nomb(i, b, plaza, new DateOnly(2025, 6, 1), null, true));
        Assert.Equal("ex_nombramiento_plaza_sustitucion", ex?.ConstraintName);
    }

    [Fact]
    public async Task Una_sola_ausencia_abierta_por_plaza()
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion("e2-aus");
        var plaza = await Plaza(d, i, "E2-4");
        var p = await Persona(d, i, "2-0004-0001");
        await using var db = d.Admin();
        db.AusenciasTitularPlaza.Add(new AusenciaTitularPlaza { InstitucionId = i, PlazaId = plaza, PersonaId = p, Desde = new DateOnly(2025, 1, 1), Motivo = "Incapacidad", FechaRegistro = DateTimeOffset.UtcNow });
        // Una cerrada no cuenta; una segunda abierta si.
        db.AusenciasTitularPlaza.Add(new AusenciaTitularPlaza { InstitucionId = i, PlazaId = plaza, PersonaId = p, Desde = new DateOnly(2024, 1, 1), Hasta = new DateOnly(2024, 2, 1), Motivo = "Permiso", FechaRegistro = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        db.AusenciasTitularPlaza.Add(new AusenciaTitularPlaza { InstitucionId = i, PlazaId = plaza, PersonaId = p, Desde = new DateOnly(2025, 3, 1), Motivo = "Otra", FechaRegistro = DateTimeOffset.UtcNow });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal("23505", (ex.InnerException as PostgresException)?.SqlState);
    }

    private async Task<(long Inst, long Ausencia, long Manual, long Requisito)> Sembrar(string codigo)
    {
        var d = new DatosTenant(pg);
        var i = await d.Institucion(codigo);
        var plaza = await Plaza(d, i, codigo + "-P");
        var p = await Persona(d, i, codigo + "-ced");
        await using var db = d.Admin();
        var au = new AusenciaTitularPlaza { InstitucionId = i, PlazaId = plaza, PersonaId = p, Desde = new DateOnly(2025, 1, 1), Motivo = "M", FechaRegistro = DateTimeOffset.UtcNow };
        var m = new ManualPuestoEspecifico { InstitucionId = i, PlazaId = plaza, FechaActualizacion = DateTimeOffset.UtcNow };
        db.AddRange(au, m);
        await db.SaveChangesAsync();
        var r = new RequisitoPuestoEspecifico { InstitucionId = i, ManualPuestoEspecificoId = m.Id, Tipo = TipoRequisitoEspecifico.Legal, Texto = "t", Orden = 1 };
        db.Add(r);
        await db.SaveChangesAsync();
        return (i, au.Id, m.Id, r.Id);
    }

    [Fact]
    public async Task Rls_aisla_lectura_en_las_tres_tablas_nuevas()
    {
        var a = await Sembrar("e2-rls-a");
        var b = await Sembrar("e2-rls-b");
        foreach (var t in Tablas)
        {
            Assert.Equal(1, await ContarComoApp(a.Inst, t));
            Assert.Equal(1, await ContarComoApp(b.Inst, t));
        }
    }

    [Fact]
    public async Task Rls_rechaza_escritura_cruzada()
    {
        var a = await Sembrar("e2-rlsw-a");
        var b = await Sembrar("e2-rlsw-b");
        // Como la institucion A, intentar insertar filas con institucion_id de B (FK validas de B).
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await Fijar(cn, b.Inst);
        long plazaB, personaB;
        await using (var q = new NpgsqlCommand("SELECT plaza_id, persona_id FROM ausencia_titular_plaza", cn))
        await using (var rd = await q.ExecuteReaderAsync())
        {
            await rd.ReadAsync();
            plazaB = rd.GetInt64(0);
            personaB = rd.GetInt64(1);
        }
        await Fijar(cn, a.Inst);
        var sqls = new[]
        {
            $"INSERT INTO ausencia_titular_plaza (institucion_id, plaza_id, persona_id, desde, motivo, fecha_registro) VALUES ({b.Inst}, {plazaB}, {personaB}, '2020-01-01', 'x', now())",
            $"INSERT INTO manual_puesto_especifico (institucion_id, plaza_id, colegio_profesional, finalizado, fecha_actualizacion) VALUES ({b.Inst}, {plazaB}, false, false, now())",
            $"INSERT INTO requisito_puesto_especifico (institucion_id, manual_puesto_especifico_id, tipo, texto, orden) VALUES ({b.Inst}, {b.Manual}, 'Legal', 't', 2)",
        };
        foreach (var sql in sqls)
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var cmd = new NpgsqlCommand(sql, cn);
                await cmd.ExecuteNonQueryAsync();
            });
            Assert.Equal("42501", ex.SqlState);
        }
    }

    [Fact]
    public async Task Requisito_no_puede_referenciar_grado_de_otra_institucion()
    {
        var a = await Sembrar("e2-grado-a");
        var b = await Sembrar("e2-grado-b");
        var d = new DatosTenant(pg);
        await using var db = d.Admin();
        var grado = new CatalogoGradoAcademico { InstitucionId = b.Inst, Nombre = "Grado B", TipoCategoria = default };
        db.CatalogoGradosAcademicos.Add(grado);
        await db.SaveChangesAsync();
        db.RequisitosPuestoEspecifico.Add(new RequisitoPuestoEspecifico
        {
            InstitucionId = a.Inst, ManualPuestoEspecificoId = a.Manual, Tipo = TipoRequisitoEspecifico.Academico,
            GradoAcademicoId = grado.Id, Texto = "t", Orden = 5,
        });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal("23503", (ex.InnerException as PostgresException)?.SqlState);
    }

    private static async Task Fijar(NpgsqlConnection cn, long inst)
    {
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn);
        set.Parameters.AddWithValue("i", inst.ToString());
        await set.ExecuteScalarAsync();
    }

    private async Task<int> ContarComoApp(long inst, string tabla)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await Fijar(cn, inst);
        await using var cmd = new NpgsqlCommand($"SELECT count(*)::int FROM {tabla}", cn);
        return (int)(await cmd.ExecuteScalarAsync())!;
    }
}
