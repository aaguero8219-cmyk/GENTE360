using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 7: cierre diario de vencimientos y novedad de baja a planilla.</summary>
public class CierreVencimientosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Base(DatosTenant D, long Inst, long PersonaId, long ReglaId);

    private async Task<Base> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "2-2222-" + codigo,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        var r = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2020, 1, 1) };
        db.Personas.Add(p);
        db.ReglasCarrera.Add(r);
        await db.SaveChangesAsync();
        return new Base(d, inst, p.Id, r.Id);
    }

    private static ReconocimientoCarrera Rec(Base b, long atestadoId, DateOnly? ultimoDia, bool sinVenc = false) => new()
    {
        InstitucionId = b.Inst, PersonaId = b.PersonaId, AtestadoTipo = "GradoAcademico", AtestadoId = atestadoId,
        Origen = OrigenReconocimiento.Local, Puntos = 6m, Rige = new(2024, 3, 1), UltimoDiaPago = ultimoDia, SinVencimiento = sinVenc,
        NormaSustento = "Ley 2166 art. 12", DocumentoSustentoId = 77,
        ReglaAplicadaId = b.ReglaId, ValorPuntoSnapshot = 1500m, Estado = EstadoReconocimiento.Vigente,
    };

    private static async Task<ResumenCierre> Cerrar(Base b, DateOnly hoy)
    {
        await using var db = b.D.Admin();
        return await new CierreVencimientosCarrera(db, new ReconocimientoRepositorio(db)).EjecutarAsync(b.Inst, hoy, default);
    }

    [Fact]
    public async Task Cierre_mueve_a_historico_el_dia_siguiente_al_ultimo_pago_y_genera_baja()
    {
        var b = await Preparar("cierre-basico");
        await using var db = b.D.Admin();
        var vence = Rec(b, 1, new DateOnly(2029, 2, 28));
        var vigente = Rec(b, 2, new DateOnly(2030, 1, 31));
        var sinVenc = Rec(b, 3, null, sinVenc: true);
        db.Reconocimientos.AddRange(vence, vigente, sinVenc);
        await db.SaveChangesAsync();

        // El ultimo dia de pago todavia paga: no se cierra.
        var r0 = await Cerrar(b, new DateOnly(2029, 2, 28));
        Assert.Equal(0, r0.Cerrados);

        var r1 = await Cerrar(b, new DateOnly(2029, 3, 1));
        Assert.Equal(new ResumenCierre(1, 1), r1);

        await using var v = b.D.Admin();
        var f = await v.Reconocimientos.AsNoTracking().SingleAsync(x => x.Id == vence.Id);
        Assert.Equal(EstadoReconocimiento.Historico, f.Estado);
        Assert.Equal(CausaCierre.Vencimiento, f.CausaCierre);
        Assert.Equal(EstadoReconocimiento.Vigente, (await v.Reconocimientos.AsNoTracking().SingleAsync(x => x.Id == vigente.Id)).Estado);
        Assert.Equal(EstadoReconocimiento.Vigente, (await v.Reconocimientos.AsNoTracking().SingleAsync(x => x.Id == sinVenc.Id)).Estado);

        var n = await v.Novedades.AsNoTracking().SingleAsync(x => x.InstitucionId == b.Inst);
        Assert.Equal(TipoNovedad.Baja, n.Tipo);
        Assert.Equal(vence.Id, n.ReconocimientoId);
        Assert.Equal(b.PersonaId, n.PersonaId);
        Assert.Equal(new DateOnly(2029, 3, 1), n.FechaEfectiva);
        Assert.Equal(6m, n.Puntos);
        Assert.Equal(9000m, n.Valor);
        Assert.Equal(1m, n.Proporcion);
        Assert.Equal(EstadoEntrega.Pendiente, n.EstadoEntrega);
        Assert.Null(n.FechaEntrega);
    }

    [Fact]
    public async Task Cierre_idempotente_no_duplica_si_no_corrio_un_dia()
    {
        var b = await Preparar("cierre-idem");
        await using var db = b.D.Admin();
        var r = Rec(b, 1, new DateOnly(2029, 2, 28));
        db.Reconocimientos.Add(r);
        await db.SaveChangesAsync();

        // El worker no corrio el 1/mar: corre el 2/mar y la fecha efectiva sigue siendo el 1/mar.
        Assert.Equal(new ResumenCierre(1, 1), await Cerrar(b, new DateOnly(2029, 3, 2)));
        Assert.Equal(new ResumenCierre(0, 0), await Cerrar(b, new DateOnly(2029, 3, 2)));
        Assert.Equal(new ResumenCierre(0, 0), await Cerrar(b, new DateOnly(2029, 3, 3)));

        await using var v = b.D.Admin();
        var n = await v.Novedades.AsNoTracking().Where(x => x.InstitucionId == b.Inst).ToListAsync();
        Assert.Single(n);
        Assert.Equal(new DateOnly(2029, 3, 1), n[0].FechaEfectiva);

        // Aunque algo intentara duplicar la Baja, el indice unico la rechaza.
        await using var dup = b.D.Admin();
        dup.Novedades.Add(new NovedadCarrera { InstitucionId = b.Inst, PersonaId = b.PersonaId, ReconocimientoId = r.Id, Tipo = TipoNovedad.Baja, Puntos = 6, Valor = 9000, Proporcion = 1, FechaEfectiva = new(2029, 3, 1) });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => dup.SaveChangesAsync());
        Assert.Equal("23505", (ex.InnerException as PostgresException)?.SqlState);
    }

    [Fact]
    public async Task Cierre_conserva_puntos_fechas_norma_resolucion_documentos()
    {
        var b = await Preparar("cierre-conserva");
        await using var db = b.D.Admin();
        var r = Rec(b, 1, new DateOnly(2029, 2, 28));
        db.Reconocimientos.Add(r);
        await db.SaveChangesAsync();

        await Cerrar(b, new DateOnly(2029, 3, 1));

        await using var v = b.D.Admin();
        var f = await v.Reconocimientos.AsNoTracking().SingleAsync(x => x.Id == r.Id);
        Assert.Equal(6m, f.Puntos);
        Assert.Equal(new DateOnly(2024, 3, 1), f.Rige);
        Assert.Equal(new DateOnly(2029, 2, 28), f.UltimoDiaPago);
        Assert.Equal("Ley 2166 art. 12", f.NormaSustento);
        Assert.Equal(77, f.DocumentoSustentoId);
        Assert.Equal(b.ReglaId, f.ReglaAplicadaId);
        Assert.Equal(1500m, f.ValorPuntoSnapshot);
        Assert.Equal("GradoAcademico", f.AtestadoTipo);
        Assert.Equal(1, f.AtestadoId);
    }

    [Fact]
    public async Task Cierre_solo_afecta_a_su_institucion()
    {
        var a = await Preparar("cierre-inst-a");
        var b = await Preparar("cierre-inst-b");
        await using (var db = a.D.Admin())
        {
            db.Reconocimientos.Add(Rec(a, 1, new DateOnly(2029, 2, 28)));
            db.Reconocimientos.Add(Rec(b, 1, new DateOnly(2029, 2, 28)));
            await db.SaveChangesAsync();
        }
        Assert.Equal(1, (await Cerrar(a, new DateOnly(2029, 3, 1))).Cerrados);
        await using var v = a.D.Admin();
        Assert.Equal(EstadoReconocimiento.Vigente, (await v.Reconocimientos.AsNoTracking().SingleAsync(x => x.InstitucionId == b.Inst)).Estado);
    }

    [Fact]
    public async Task Novedad_la_app_no_puede_borrar_y_esta_aislada_por_rls()
    {
        var a = await Preparar("nov-rls-a");
        var b = await Preparar("nov-rls-b");
        await using (var db = a.D.Admin())
        {
            db.Novedades.Add(new NovedadCarrera { InstitucionId = a.Inst, PersonaId = a.PersonaId, Tipo = TipoNovedad.Alta, Puntos = 6, Valor = 9000, Proporcion = 1, FechaEfectiva = new(2029, 3, 1) });
            db.Novedades.Add(new NovedadCarrera { InstitucionId = b.Inst, PersonaId = b.PersonaId, Tipo = TipoNovedad.Alta, Puntos = 6, Valor = 9000, Proporcion = 1, FechaEfectiva = new(2029, 3, 1) });
            await db.SaveChangesAsync();
        }

        foreach (var inst in new[] { a.Inst, b.Inst })
        {
            await using var cn = new NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
            { set.Parameters.AddWithValue("i", inst.ToString()); await set.ExecuteScalarAsync(); }
            await using (var cmd = new NpgsqlCommand("SELECT count(*)::int FROM novedad_carrera", cn))
                Assert.Equal(1, (int)(await cmd.ExecuteScalarAsync())!);
            await using var del = new NpgsqlCommand("DELETE FROM novedad_carrera", cn);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => del.ExecuteNonQueryAsync());
            Assert.Equal("42501", ex.SqlState);
        }

        await using var cn2 = new NpgsqlConnection(pg.CadenaApp);
        await cn2.OpenAsync();
        await using var pol = new NpgsqlCommand("SELECT count(*)::int FROM pg_policies WHERE tablename = 'novedad_carrera' AND policyname='aislamiento_institucion'", cn2);
        Assert.Equal(1, (int)(await pol.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Indice_unico_solo_restringe_la_Baja_y_permite_varios_Cambio_por_reconocimiento()
    {
        var b = await Preparar("nov-indice");
        await using var db = b.D.Admin();
        var r = Rec(b, 1, new DateOnly(2029, 2, 28));
        db.Reconocimientos.Add(r);
        await db.SaveChangesAsync();

        NovedadCarrera N(TipoNovedad t, int dia) => new() { InstitucionId = b.Inst, PersonaId = b.PersonaId, ReconocimientoId = r.Id, Tipo = t, Puntos = 6, Valor = 9000, Proporcion = 1, FechaEfectiva = new DateOnly(2027, 1, dia) };

        await using var c = b.D.Admin();
        c.Novedades.AddRange(N(TipoNovedad.Cambio, 1), N(TipoNovedad.Cambio, 2));
        await c.SaveChangesAsync(); // dos Cambio del mismo reconocimiento: permitido

        await using var b1 = b.D.Admin();
        b1.Novedades.Add(N(TipoNovedad.Baja, 3));
        await b1.SaveChangesAsync();
        await using var b2 = b.D.Admin();
        b2.Novedades.Add(N(TipoNovedad.Baja, 4));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => b2.SaveChangesAsync());
        Assert.Equal("23505", (ex.InnerException as PostgresException)?.SqlState);
    }
}
