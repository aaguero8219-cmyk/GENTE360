using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Carrera;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 9: export de novedades a planilla (CSV definido por Gente 360) y conciliacion con lo pagado.</summary>
public class ExportadorNovedadesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Base(DatosTenant D, long Inst, long PersonaId, string Cedula, long ReglaId);

    private async Task<Base> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var ced = "3-3333-" + codigo;
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = ced,
            Nombre = "Ana", PrimerApellido = "Mora", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        var r = new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2020, 1, 1) };
        db.Personas.Add(p);
        db.ReglasCarrera.Add(r);
        await db.SaveChangesAsync();
        return new Base(d, inst, p.Id, ced, r.Id);
    }

    private static async Task<long> Reconocimiento(Base b, DateOnly rige)
    {
        await using var db = b.D.Admin();
        var rec = new ReconocimientoCarrera
        {
            InstitucionId = b.Inst, PersonaId = b.PersonaId, AtestadoTipo = "GradoAcademico", AtestadoId = rige.DayOfYear + rige.Month, Origen = OrigenReconocimiento.Local,
            Puntos = 6m, Rige = rige, UltimoDiaPago = rige.AddYears(5), NormaSustento = "N", DocumentoSustentoId = 7,
            ReglaAplicadaId = b.ReglaId, ValorPuntoSnapshot = 1500m, Estado = EstadoReconocimiento.Vigente,
        };
        db.Reconocimientos.Add(rec);
        await db.SaveChangesAsync();
        return rec.Id;
    }

    private static NovedadCarrera Nov(Base b, long? recId, TipoNovedad tipo, decimal puntos, DateOnly efectiva, EstadoEntrega e = EstadoEntrega.Pendiente) => new()
    {
        InstitucionId = b.Inst, PersonaId = b.PersonaId, ReconocimientoId = recId, Tipo = tipo, Puntos = puntos, Valor = puntos * 1500m,
        Proporcion = 1m, FechaEfectiva = efectiva, EstadoEntrega = e,
        FechaEntrega = e == EstadoEntrega.Entregada ? new DateOnly(2026, 1, 1) : null,
    };

    private static async Task<ResultadoExportNovedades> Exportar(Base b, DateOnly? hasta = null, bool incluir = false)
    {
        await using var db = b.D.Admin();
        return await new ExportadorNovedadesCarrera(db).ExportarAsync(b.Inst, hasta, incluir, new DateOnly(2026, 12, 25), default);
    }

    [Fact]
    public async Task Export_devuelve_csv_con_columnas_definidas_por_gente360()
    {
        var b = await Preparar("exp-cols");
        await using (var db = b.D.Admin())
        {
            db.Novedades.Add(Nov(b, null, TipoNovedad.Baja, 6m, new DateOnly(2026, 3, 1)));
            await db.SaveChangesAsync();
        }
        var r = await Exportar(b);
        var lineas = r.Csv.TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        Assert.Equal("cedula,nombre,tipo,puntos,valor_punto,proporcion,monto,fecha_efectiva,retroactivo", lineas[0]);
        Assert.Equal(2, lineas.Length);
        Assert.Equal(1, r.Filas);
        Assert.Equal("3-3333-exp-cols,Ana Mora,Baja,6.00,1500.00,1.0000,9000.00,2026-03-01,no", lineas[1]);
    }

    [Fact]
    public async Task Export_no_repite_entregadas_salvo_que_se_solicite()
    {
        var b = await Preparar("exp-repite");
        await using (var db = b.D.Admin())
        {
            db.Novedades.Add(Nov(b, null, TipoNovedad.Baja, 6m, new DateOnly(2026, 3, 1)));
            db.Novedades.Add(Nov(b, null, TipoNovedad.Baja, 2m, new DateOnly(2026, 2, 1), EstadoEntrega.Entregada));
            await db.SaveChangesAsync();
        }
        var r1 = await Exportar(b);
        Assert.Equal(1, r1.Filas);
        await using (var v = b.D.Admin())
        {
            var todas = await v.Novedades.AsNoTracking().Where(n => n.InstitucionId == b.Inst).ToListAsync();
            Assert.All(todas, n => Assert.Equal(EstadoEntrega.Entregada, n.EstadoEntrega));
            var nueva = todas.Single(n => n.Puntos == 6m);
            Assert.Equal(new DateOnly(2026, 12, 25), nueva.FechaEntrega);
            Assert.Equal(new DateOnly(2026, 3, 1), nueva.FechaEfectiva);
            Assert.Equal(9000m, nueva.Valor);
        }
        var r2 = await Exportar(b);
        Assert.Equal(0, r2.Filas);
        var r3 = await Exportar(b, incluir: true);
        Assert.Equal(2, r3.Filas);
    }

    [Fact]
    public async Task Consultar_no_marca_entregadas_y_exportar_a_la_vez_no_repite()
    {
        var b = await Preparar("exp-cons");
        await using (var db = b.D.Admin())
        {
            db.Novedades.Add(Nov(b, null, TipoNovedad.Baja, 6m, new DateOnly(2026, 3, 1)));
            await db.SaveChangesAsync();
        }
        await using (var db = b.D.Admin())
        {
            var fila = Assert.Single(await new ExportadorNovedadesCarrera(db).ConsultarAsync(b.Inst, null, false));
            Assert.Equal((9000m, "Pendiente"), (fila.Monto, fila.EstadoEntrega));
            Assert.True(await db.Novedades.AllAsync(n => n.InstitucionId != b.Inst || n.EstadoEntrega == EstadoEntrega.Pendiente));
        }
        var r = await Task.WhenAll(Exportar(b), Exportar(b), Exportar(b));
        Assert.Equal(1, r.Sum(x => x.Filas));
    }

    [Fact]
    public async Task Conciliar_ignora_guiones_y_espacios_en_cedula()
    {
        var b = await Preparar("exp-guion");
        await using (var db = b.D.Admin())
        {
            db.Novedades.Add(Nov(b, null, TipoNovedad.Alta, 6m, new DateOnly(2026, 1, 1), EstadoEntrega.Entregada));
            await db.SaveChangesAsync();
        }
        await using var c = b.D.Admin();
        var svc = new ExportadorNovedadesCarrera(c);
        var sinGuiones = b.Cedula.Replace("-", "");
        Assert.Empty((await svc.ConciliarAsync(b.Inst, $"cedula,puntos_pagados\n{sinGuiones},4\n {b.Cedula} ,2\n", default)).Diferencias);
        var d = Assert.Single((await svc.ConciliarAsync(b.Inst, $"cedula,puntos_pagados\n{sinGuiones},5\n", default)).Diferencias);
        Assert.Equal((b.Cedula, 1m), (d.Cedula, d.Diferencia));
    }

    [Fact]
    public async Task Export_alta_posterior_al_rige_indica_retroactivo()
    {
        var b = await Preparar("exp-retro");
        var recA = await Reconocimiento(b, new DateOnly(2026, 1, 1));
        var recB = await Reconocimiento(b, new DateOnly(2026, 4, 1));
        await using (var db = b.D.Admin())
        {
            db.Novedades.Add(Nov(b, recA, TipoNovedad.Alta, 6m, new DateOnly(2026, 4, 1)));   // rige 1 ene, paga desde abril: retroactivo
            db.Novedades.Add(Nov(b, recB, TipoNovedad.Alta, 4m, new DateOnly(2026, 4, 1)));   // rige = efectiva: no
            await db.SaveChangesAsync();
        }
        var r = await Exportar(b);
        var filas = r.Csv.TrimEnd().Split('\n').Skip(1).Select(l => l.TrimEnd('\r').Split(',')).ToList();
        Assert.Equal("si", filas.Single(f => f[3] == "6.00")[8]);
        Assert.Equal("no", filas.Single(f => f[3] == "4.00")[8]);
    }

    [Fact]
    public async Task Export_periodo_limita_por_fecha_efectiva()
    {
        var b = await Preparar("exp-periodo");
        await using (var db = b.D.Admin())
        {
            db.Novedades.Add(Nov(b, null, TipoNovedad.Baja, 6m, new DateOnly(2026, 3, 1)));
            db.Novedades.Add(Nov(b, null, TipoNovedad.Baja, 2m, new DateOnly(2026, 6, 1)));
            await db.SaveChangesAsync();
        }
        Assert.Equal(1, (await Exportar(b, new DateOnly(2026, 3, 31))).Filas);
    }

    [Fact]
    public async Task Conciliacion_lista_diferencias_por_persona()
    {
        var b = await Preparar("exp-conc");
        await using (var db = b.D.Admin())
        {
            db.Novedades.Add(Nov(b, null, TipoNovedad.Alta, 6m, new DateOnly(2026, 1, 1), EstadoEntrega.Entregada));
            db.Novedades.Add(Nov(b, null, TipoNovedad.Baja, 2m, new DateOnly(2026, 2, 1), EstadoEntrega.Entregada));
            db.Novedades.Add(Nov(b, null, TipoNovedad.Alta, 50m, new DateOnly(2026, 3, 1))); // pendiente: no se espera
            await db.SaveChangesAsync();
        }
        await using var c = b.D.Admin();
        var svc = new ExportadorNovedadesCarrera(c);
        // esperado = 6 - 2 = 4
        var ok = await svc.ConciliarAsync(b.Inst, $"cedula,puntos_pagados\n{b.Cedula},4\n", default);
        Assert.Empty(ok.Diferencias);
        var mal = await svc.ConciliarAsync(b.Inst, $"cedula,puntos_pagados\n{b.Cedula},5.5\n=cmd,1\n", default);
        var d = Assert.Single(mal.Diferencias);
        Assert.Equal(b.Cedula, d.Cedula);
        Assert.Equal(4m, d.PuntosEsperados);
        Assert.Equal(5.5m, d.PuntosPagados);
        Assert.Equal(-1.5m, d.Diferencia);
        Assert.Single(mal.Errores);
        // persona con novedades entregadas que planilla no pago: diferencia
        var falta = await svc.ConciliarAsync(b.Inst, "cedula,puntos_pagados\n9-9999-x,0\n", default);
        Assert.Contains(falta.Diferencias, x => x.Cedula == b.Cedula && x.PuntosPagados == 0m && x.Diferencia == 4m);
    }
}
