using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 4: reconocimiento de carrera (agregado con estado) y saldo de horas.</summary>
public class ReconocimientoCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Base(DatosTenant D, long Inst, long PersonaId, long ReglaId);

    private async Task<Base> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "1-1111-" + codigo,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        var r = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2020, 1, 1) };
        db.Personas.Add(p);
        db.ReglasCarrera.Add(r);
        await db.SaveChangesAsync();
        return new Base(d, inst, p.Id, r.Id);
    }

    private static ReconocimientoCarrera Rec(Base b, OrigenReconocimiento origen = OrigenReconocimiento.Local, long? atestadoId = 10, string? externa = null) => new()
    {
        InstitucionId = b.Inst, PersonaId = b.PersonaId, AtestadoTipo = atestadoId is null ? null : "GradoAcademico", AtestadoId = atestadoId,
        Origen = origen, ReferenciaAtestadoExterno = externa, Puntos = 6m, Rige = new(2024, 3, 1), SinVencimiento = false,
        ReglaAplicadaId = b.ReglaId, ValorPuntoSnapshot = 1500m, Estado = EstadoReconocimiento.Vigente,
    };

    private static async Task<string?> SqlState(Func<Task> accion)
    {
        var ex = await Assert.ThrowsAsync<DbUpdateException>(accion);
        return (ex.InnerException as PostgresException)?.SqlState;
    }

    [Fact]
    public async Task Reconocimiento_unico_por_atestado_local()
    {
        var b = await Preparar("rec-unico");
        await using var db = b.D.Admin();
        db.Reconocimientos.Add(Rec(b));
        await db.SaveChangesAsync();
        await using var db2 = b.D.Admin();
        db2.Reconocimientos.Add(Rec(b));
        Assert.Equal("23505", await SqlState(() => db2.SaveChangesAsync()));

        // Otro atestado del mismo tipo: permitido.
        await using var db3 = b.D.Admin();
        db3.Reconocimientos.Add(Rec(b, atestadoId: 11));
        await db3.SaveChangesAsync();
    }

    [Fact]
    public async Task Reconocimiento_sin_vencimiento_exige_norma_y_documento()
    {
        var b = await Preparar("rec-sinvenc");
        await using var db = b.D.Admin();
        var r = Rec(b); r.SinVencimiento = true;
        db.Reconocimientos.Add(r);
        Assert.Equal("23514", await SqlState(() => db.SaveChangesAsync()));

        await using var db2 = b.D.Admin();
        var r2 = Rec(b); r2.SinVencimiento = true; r2.NormaSustento = "Ley X";
        db2.Reconocimientos.Add(r2);
        Assert.Equal("23514", await SqlState(() => db2.SaveChangesAsync()));

        await using var db3 = b.D.Admin();
        var r3 = Rec(b); r3.SinVencimiento = true; r3.NormaSustento = "Ley X"; r3.DocumentoSustentoId = 99;
        db3.Reconocimientos.Add(r3);
        await db3.SaveChangesAsync();
    }

    [Fact]
    public async Task Reconocimiento_migrado_sin_atestado_local_permitido()
    {
        var b = await Preparar("rec-migrado");
        await using var db = b.D.Admin();
        db.Reconocimientos.Add(Rec(b, OrigenReconocimiento.Migrado, atestadoId: null, externa: "EXT-1"));
        // Dos migrados sin atestado local no chocan entre si; otra referencia externa tampoco.
        db.Reconocimientos.Add(Rec(b, OrigenReconocimiento.OtraInstitucion, atestadoId: null, externa: "EXT-2"));
        await db.SaveChangesAsync();
        await using var db2 = b.D.Admin();
        db2.Reconocimientos.Add(Rec(b, OrigenReconocimiento.Migrado, atestadoId: null, externa: "EXT-1"));
        Assert.Equal("23505", await SqlState(() => db2.SaveChangesAsync())); // misma persona + misma referencia externa
    }

    [Fact]
    public async Task Reconocimiento_es_agregado_con_estado()
    {
        var b = await Preparar("rec-agregado");
        await using var db = b.D.Admin();
        var r = Rec(b);
        db.Reconocimientos.Add(r);
        await db.SaveChangesAsync();

        await using var db2 = b.D.Admin();
        var repo = new ReconocimientoRepositorio(db2);
        await repo.CerrarAsync(r.Id, CausaCierre.Vencimiento, new DateOnly(2029, 2, 28), default);

        await using var db3 = b.D.Admin();
        var f = await db3.Reconocimientos.AsNoTracking().SingleAsync(x => x.Id == r.Id);
        Assert.Equal(EstadoReconocimiento.Historico, f.Estado);
        Assert.Equal(CausaCierre.Vencimiento, f.CausaCierre);
        Assert.Equal(new DateOnly(2029, 2, 28), f.UltimoDiaPago);
        // Hechos resueltos intactos.
        Assert.Equal(6m, f.Puntos);
        Assert.Equal(new DateOnly(2024, 3, 1), f.Rige);
        Assert.Equal(b.ReglaId, f.ReglaAplicadaId);
        Assert.Equal(1500m, f.ValorPuntoSnapshot);

        // Cerrar lo ya cerrado no cambia nada (idempotente, no pisa la causa original).
        await using var db4 = b.D.Admin();
        await new ReconocimientoRepositorio(db4).CerrarAsync(r.Id, CausaCierre.FinRelacion, new DateOnly(2030, 1, 1), default);
        await using var db5 = b.D.Admin();
        Assert.Equal(CausaCierre.Vencimiento, (await db5.Reconocimientos.AsNoTracking().SingleAsync(x => x.Id == r.Id)).CausaCierre);
    }

    [Fact]
    public async Task Repositorio_crea_consulta_y_detecta_reconocimiento_local()
    {
        var b = await Preparar("rec-repo");
        await using var db = b.D.Admin();
        // El contexto admin (superusuario) no pasa por RLS: ids de atestado propios de esta prueba.
        var repo = new ReconocimientoRepositorio(db);
        Assert.False(await repo.ExisteReconocimientoLocalAsync("GradoAcademico", 7001, default));
        await repo.CrearAsync(Rec(b, atestadoId: 7001), default);
        Assert.True(await repo.ExisteReconocimientoLocalAsync("GradoAcademico", 7001, default));
        Assert.False(await repo.ExisteReconocimientoLocalAsync("GradoAcademico", 7002, default));
        Assert.Single(await repo.PorPersonaAsync(b.PersonaId, default));
    }

    [Fact]
    public async Task Reconocimiento_y_saldo_la_app_no_puede_borrar_y_estan_aislados_por_rls()
    {
        var a = await Preparar("rec-rls-a");
        var b = await Preparar("rec-rls-b");
        await using (var db = a.D.Admin())
        {
            db.Reconocimientos.Add(Rec(a));
            db.SaldosHorasCarrera.Add(new SaldoHorasCarrera { InstitucionId = a.Inst, PersonaId = a.PersonaId, Modalidad = ModalidadCurso.Aprovechamiento, HorasRecibidas = 40, HorasDisponibles = 40 });
            db.Reconocimientos.Add(Rec(b));
            db.SaldosHorasCarrera.Add(new SaldoHorasCarrera { InstitucionId = b.Inst, PersonaId = b.PersonaId, Modalidad = ModalidadCurso.Participacion, HorasRecibidas = 8, HorasDisponibles = 8 });
            await db.SaveChangesAsync();
        }

        foreach (var inst in new[] { a.Inst, b.Inst })
        {
            await using var cn = new NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
            { set.Parameters.AddWithValue("i", inst.ToString()); await set.ExecuteScalarAsync(); }
            foreach (var tabla in new[] { "reconocimiento_carrera", "saldo_horas_carrera" })
            {
                await using var cmd = new NpgsqlCommand($"SELECT count(*)::int FROM {tabla}", cn);
                Assert.Equal(1, (int)(await cmd.ExecuteScalarAsync())!);
            }
            // Sin DELETE para el rol de la app: ni siquiera sobre las propias filas.
            await using var del = new NpgsqlCommand("DELETE FROM reconocimiento_carrera", cn);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => del.ExecuteNonQueryAsync());
            Assert.Equal("42501", ex.SqlState);
        }

        await using var cn2 = new NpgsqlConnection(pg.CadenaApp);
        await cn2.OpenAsync();
        await using var pol = new NpgsqlCommand("SELECT count(*)::int FROM pg_policies WHERE tablename IN ('reconocimiento_carrera','saldo_horas_carrera') AND policyname='aislamiento_institucion'", cn2);
        Assert.Equal(2, (int)(await pol.ExecuteScalarAsync())!);
    }
}
