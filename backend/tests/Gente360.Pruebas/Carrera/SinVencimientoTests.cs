using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Carrera;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 10: marca "sin vencimiento" (pre-Ley 9635) y reconocimiento unico.</summary>
public class SinVencimientoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 12, 25);

    private sealed record Base(DatosTenant D, long Inst, long PersonaId, long ReglaId);

    private async Task<Base> Preparar(string codigo, bool conNombramientoContinuo = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "1-2222-" + codigo,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2010, 1, 1), FechaBaseAntiguedad = new DateOnly(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        var r = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2010, 1, 1) };
        db.Personas.Add(p);
        db.ReglasCarrera.Add(r);
        await db.SaveChangesAsync();
        if (conNombramientoContinuo) await Nombrar(db, inst, p.Id, new(2010, 1, 1), null);
        return new Base(d, inst, p.Id, r.Id);
    }

    private static async Task Nombrar(Gente360.Infraestructura.Persistencia.Gente360DbContext db, long inst, long persona, DateOnly desde, DateOnly? hasta)
    {
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = "C", Jornada = "T", Condicion = Condicion.Propiedad,
            VigenciaDesde = desde, VigenciaHasta = hasta, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<long> Reconocimiento(Base b, DateOnly rige, long atestado = 1)
    {
        await using var db = b.D.Admin();
        var r = new ReconocimientoCarrera
        {
            InstitucionId = b.Inst, PersonaId = b.PersonaId, AtestadoTipo = "GradoAcademico", AtestadoId = atestado, Origen = OrigenReconocimiento.Local,
            Puntos = 6m, Rige = rige, ReglaAplicadaId = b.ReglaId, ValorPuntoSnapshot = 1500m, Estado = EstadoReconocimiento.Vigente,
        };
        db.Reconocimientos.Add(r);
        await db.SaveChangesAsync();
        return r.Id;
    }

    private static Task<RespuestaMarcaSinVencimiento> Marcar(Base b, long id, string? norma, long? doc)
    {
        return MarcarAsync(b, id, norma, doc);
    }

    private static async Task<RespuestaMarcaSinVencimiento> MarcarAsync(Base b, long id, string? norma, long? doc)
    {
        await using var db = b.D.Admin();
        return await new MarcadorSinVencimientoCarrera(db).MarcarAsync(b.Inst, id, norma, doc, Hoy, default);
    }

    private async Task<ReconocimientoCarrera> Leer(Base b, long id)
    {
        await using var db = b.D.Admin();
        return await db.Reconocimientos.AsNoTracking().SingleAsync(x => x.Id == id);
    }

    [Fact]
    public async Task Marcar_sin_vencimiento_exige_resolucion_y_continuidad()
    {
        var b = await Preparar("sv-exige");
        var id = await Reconocimiento(b, new(2015, 5, 1));

        Assert.Equal(ResultadoMarcaSinVencimiento.FaltaResolucion, (await Marcar(b, id, null, 77)).Resultado);
        Assert.Equal(ResultadoMarcaSinVencimiento.FaltaResolucion, (await Marcar(b, id, "  ", 77)).Resultado);
        Assert.Equal(ResultadoMarcaSinVencimiento.FaltaContinuidad, (await Marcar(b, id, "Resoluci\u00f3n DG-1", null)).Resultado);
        Assert.False((await Leer(b, id)).SinVencimiento);

        Assert.Equal(ResultadoMarcaSinVencimiento.Marcado, (await Marcar(b, id, "Resoluci\u00f3n DG-1", 77)).Resultado);
        var f = await Leer(b, id);
        Assert.True(f.SinVencimiento);
        Assert.False(f.SinVencimientoEnRevision);
        Assert.Equal("Resoluci\u00f3n DG-1", f.NormaSustento);
        Assert.Equal(77, f.DocumentoSustentoId);
    }

    [Fact]
    public async Task Interrupcion_local_deja_la_marca_en_revision()
    {
        var b = await Preparar("sv-hueco", conNombramientoContinuo: false);
        await using (var db = b.D.Admin())
        {
            await Nombrar(db, b.Inst, b.PersonaId, new(2010, 1, 1), new(2016, 1, 1));
            await Nombrar(db, b.Inst, b.PersonaId, new(2017, 6, 1), null); // hueco 2016-01-01 .. 2017-06-01
        }
        var id = await Reconocimiento(b, new(2012, 5, 1));

        var r = await Marcar(b, id, "Resoluci\u00f3n DG-2", 88);
        Assert.Equal(ResultadoMarcaSinVencimiento.EnRevision, r.Resultado);
        var f = await Leer(b, id);
        Assert.False(f.SinVencimiento);          // no se aplica sola
        Assert.True(f.SinVencimientoEnRevision);
        Assert.Equal(EstadoReconocimiento.Vigente, f.Estado);
        Assert.Equal(88, f.DocumentoSustentoId); // el sustento queda guardado para la revision
    }

    [Fact]
    public async Task Hueco_anterior_al_rige_no_cuenta_como_interrupcion()
    {
        var b = await Preparar("sv-hueco-previo", conNombramientoContinuo: false);
        await using (var db = b.D.Admin())
        {
            await Nombrar(db, b.Inst, b.PersonaId, new(2005, 1, 1), new(2006, 1, 1));
            await Nombrar(db, b.Inst, b.PersonaId, new(2008, 1, 1), null);
        }
        var id = await Reconocimiento(b, new(2012, 5, 1));
        Assert.Equal(ResultadoMarcaSinVencimiento.Marcado, (await Marcar(b, id, "Resoluci\u00f3n DG-3", 5)).Resultado);
    }

    [Fact]
    public async Task Nombramientos_consecutivos_no_son_hueco()
    {
        // VigenciaHasta es exclusivo ([desde, hasta)): el siguiente empieza el mismo dia en que termina el anterior.
        var b = await Preparar("sv-consecutivos", conNombramientoContinuo: false);
        await using (var db = b.D.Admin())
        {
            await Nombrar(db, b.Inst, b.PersonaId, new(2010, 1, 1), new(2011, 1, 1));
            await Nombrar(db, b.Inst, b.PersonaId, new(2011, 1, 1), null);
        }
        var id = await Reconocimiento(b, new(2010, 6, 1));
        Assert.Equal(ResultadoMarcaSinVencimiento.Marcado, (await Marcar(b, id, "R", 3)).Resultado);
    }

    [Fact]
    public async Task Re_marcar_no_revoca_una_marca_aplicada()
    {
        var b = await Preparar("sv-idem", conNombramientoContinuo: false);
        await using (var db = b.D.Admin()) await Nombrar(db, b.Inst, b.PersonaId, new(2010, 1, 1), null);
        var id = await Reconocimiento(b, new(2015, 1, 1));
        Assert.Equal(ResultadoMarcaSinVencimiento.Marcado, (await Marcar(b, id, "R1", 3)).Resultado);

        // Aparece un hueco despues; re-marcar (incluso con otro sustento) no la revoca ni la manda a revision.
        await using (var db = b.D.Admin())
        {
            var n = await db.Nombramientos.SingleAsync(x => x.PersonaId == b.PersonaId);
            n.VigenciaHasta = new(2016, 1, 1);
            await db.SaveChangesAsync();
        }
        Assert.Equal(ResultadoMarcaSinVencimiento.Marcado, (await Marcar(b, id, "R2", 4)).Resultado);
        var f = await Leer(b, id);
        Assert.True(f.SinVencimiento);
        Assert.False(f.SinVencimientoEnRevision);
        Assert.Equal("R1", f.NormaSustento);
        Assert.Equal(3, f.DocumentoSustentoId);
    }

    [Fact]
    public async Task No_se_puede_marcar_sin_vencimiento_un_reconocimiento_posterior_al_corte()
    {
        var b = await Preparar("sv-corte");
        var posterior = await Reconocimiento(b, new(2018, 12, 4), atestado: 1); // el corte es exclusivo: Rige < corte
        var anterior = await Reconocimiento(b, new(2018, 12, 3), atestado: 2);

        Assert.Equal(ResultadoMarcaSinVencimiento.PosteriorAlCorte, (await Marcar(b, posterior, "R", 1)).Resultado);
        Assert.False((await Leer(b, posterior)).SinVencimiento);
        Assert.Equal(ResultadoMarcaSinVencimiento.Marcado, (await Marcar(b, anterior, "R", 1)).Resultado);
        Assert.Equal(ResultadoMarcaSinVencimiento.NoEncontrado, (await Marcar(b, 999999, "R", 1)).Resultado);
    }

    [Fact]
    public async Task Atestado_ya_reconocido_rechaza_nueva_solicitud_y_enlaza_original()
    {
        var b = await Preparar("sv-unico");
        await using var db = b.D.Admin();
        var repo = new ReconocimientoRepositorio(db);
        ReconocimientoCarrera Nuevo() => new()
        {
            InstitucionId = b.Inst, PersonaId = b.PersonaId, AtestadoTipo = "GradoAcademico", AtestadoId = 500, Origen = OrigenReconocimiento.Local,
            Puntos = 6m, Rige = new(2024, 3, 1), ReglaAplicadaId = b.ReglaId, ValorPuntoSnapshot = 1500m,
        };

        var primero = await repo.RegistrarLocalAsync(Nuevo(), default);
        Assert.True(primero.Creado);
        Assert.NotNull(primero.Reconocimiento);

        await using var db2 = b.D.Admin();
        var segundo = await new ReconocimientoRepositorio(db2).RegistrarLocalAsync(Nuevo(), default);
        Assert.False(segundo.Creado);
        Assert.Null(segundo.Reconocimiento);
        Assert.Equal(primero.Reconocimiento!.Id, segundo.ReconocimientoOriginalId);

        await using var db3 = b.D.Admin();
        Assert.Equal(1, await db3.Reconocimientos.CountAsync(x => x.PersonaId == b.PersonaId && x.AtestadoId == 500));
    }
}
