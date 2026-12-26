using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 6: migracion de puntos existentes (sembrado desde campos + CSV con dry-run) y conciliacion.</summary>
public class ImportadorPuntosCarreraTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 12, 25);
    private const string Cab = "cedula,descripcion,tipo_atestado,puntos,rige,ultimo_dia_pago,sin_vencimiento,resolucion,planilla_paga,origen";

    private sealed record Base(DatosTenant D, long Inst, long PersonaId, string Cedula);

    private async Task<Base> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        var cedula = "9-" + codigo;
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2010, 1, 1), FechaBaseAntiguedad = new DateOnly(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        db.ReglasCarrera.Add(new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, AniosVigencia = 5, Norma = "N", VigenteDesde = new(2000, 1, 1) });
        db.ReglasCarrera.Add(new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Aprovechamiento", HorasPorPunto = 40, MaxPuntosPorActividad = 5, AniosVigencia = 5, Norma = "N", VigenteDesde = new(2000, 1, 1) });
        db.ValoresPuntoCarrera.Add(new ValorPuntoCarrera { InstitucionId = inst, Monto = 1500m, Resolucion = "R", VigenteDesde = new(2000, 1, 1) });
        await db.SaveChangesAsync();
        return new Base(d, inst, p.Id, cedula);
    }

    private static ImportadorPuntosCarrera Imp(Gente360DbContext db) => new(db, new ReconocimientoRepositorio(db));
    private static string Csv(params string[] filas) => Cab + "\r\n" + string.Join("\r\n", filas) + "\r\n";

    [Fact]
    public async Task Migracion_valida_lista_errores_por_fila_sin_guardar()
    {
        var b = await Preparar("mig-valida");
        var csv = Csv(
            $"{b.Cedula},Licenciatura UCR,Licenciatura,6,2024-03-01,,no,Res 1,no,Migrado",
            "0-0000,Otra,Licenciatura,6,2024-03-01,,no,Res 2,no,Migrado",
            $"{b.Cedula},Sin regla,Doctorado,6,2024-03-01,,no,Res 3,no,Migrado",
            $"{b.Cedula},Puntos malos,Licenciatura,abc,2024-03-01,,no,Res 4,no,Migrado");
        await using var db = b.D.Admin();
        var r = await Imp(db).ProcesarAsync(b.Inst, csv, Hoy, aplicar: false, default);

        Assert.Equal(3, r.Errores.Count);
        Assert.Equal(new[] { 2, 3, 4 }, r.Errores.Select(e => e.Fila).ToArray());
        Assert.Equal(1, r.Validas);
        Assert.Equal(0, r.Creados);
        await using var db2 = b.D.Admin();
        Assert.Equal(0, await db2.Reconocimientos.CountAsync(x => x.InstitucionId == b.Inst));
    }

    [Fact]
    public async Task Migracion_aplicar_crea_e_es_idempotente()
    {
        var b = await Preparar("mig-aplicar");
        var csv = Csv($"{b.Cedula},Licenciatura UCR,Licenciatura,6,2025-03-01,,no,Res 1,no,Migrado");
        await using var db = b.D.Admin();
        var r = await Imp(db).ProcesarAsync(b.Inst, csv, Hoy, aplicar: true, default);
        Assert.Equal(1, r.Creados);
        await using var db2 = b.D.Admin();
        var r2 = await Imp(db2).ProcesarAsync(b.Inst, csv, Hoy, aplicar: true, default);
        Assert.Equal(0, r2.Creados);
        Assert.Equal(1, r2.Existentes);
        await using var db3 = b.D.Admin();
        var rec = await db3.Reconocimientos.SingleAsync(x => x.InstitucionId == b.Inst);
        Assert.Equal(OrigenReconocimiento.Migrado, rec.Origen);
        Assert.Equal("Licenciatura UCR", rec.ReferenciaAtestadoExterno);
        Assert.Equal(new DateOnly(2030, 2, 28), rec.UltimoDiaPago);
        Assert.Equal(1500m, rec.ValorPuntoSnapshot);
        Assert.Equal(EstadoReconocimiento.Vigente, rec.Estado);
        Assert.Equal("Res 1", rec.NormaSustento);
    }

    [Fact]
    public async Task Migracion_registro_sin_resolucion_o_rige_queda_por_validar_sin_novedad()
    {
        var b = await Preparar("mig-porvalidar");
        var csv = Csv(
            $"{b.Cedula},Sin resolucion,Licenciatura,6,2025-03-01,,no,,no,Migrado",
            $"{b.Cedula},Sin rige,Licenciatura,6,,,no,Res 2,no,Migrado");
        await using var db = b.D.Admin();
        var r = await Imp(db).ProcesarAsync(b.Inst, csv, Hoy, aplicar: true, default);

        Assert.Equal(2, r.PorValidar);
        Assert.Equal(0, r.Creados);
        Assert.Empty(r.Errores);
        Assert.All(r.Filas, f => { Assert.Equal("PorValidar", f.Resultado); Assert.False(f.GeneraNovedad); });
        await using var db2 = b.D.Admin();
        Assert.Equal(0, await db2.Reconocimientos.CountAsync(x => x.InstitucionId == b.Inst));
    }

    [Fact]
    public async Task Migracion_posterior_ley9635_y_mas_de_5_anios_entra_al_historico_y_alerta_si_planilla_paga()
    {
        var b = await Preparar("mig-ley9635");
        // Corte por defecto 2018-12-04: rige 2019-07-01 (posterior), ultimo dia 2024-06-30 (ya vencido).
        var csv = Csv(
            $"{b.Cedula},Vencida pagada,Licenciatura,6,2019-07-01,,no,Res 1,si,Migrado",
            $"{b.Cedula},Vencida no pagada,Licenciatura,6,2019-08-01,,no,Res 2,no,Migrado");
        await using var db = b.D.Admin();
        var r = await Imp(db).ProcesarAsync(b.Inst, csv, Hoy, aplicar: true, default);

        Assert.Equal(2, r.Creados);
        Assert.Equal(2, r.Historicos);
        var alerta = Assert.Single(r.Alertas);
        Assert.Equal(1, alerta.Fila);
        await using var db2 = b.D.Admin();
        var recs = await db2.Reconocimientos.Where(x => x.InstitucionId == b.Inst).ToListAsync();
        Assert.All(recs, x => { Assert.Equal(EstadoReconocimiento.Historico, x.Estado); Assert.Equal(CausaCierre.Vencimiento, x.CausaCierre); });
    }

    [Fact]
    public async Task Migracion_siembra_desde_campos_existentes()
    {
        var b = await Preparar("mig-siembra");
        await using (var db = b.D.Admin())
        {
            var nivel = await db.NivelesAcademicos.FirstAsync(n => n.Nombre == "Licenciatura");
            var inst = await db.InstitucionesEducativas.FirstAsync();
            db.GradosAcademicos.Add(new GradoAcademico
            {
                InstitucionId = b.Inst, PersonaId = b.PersonaId, EstadoVerificacion = EstadoVerificacion.Verificado, NivelAcademicoId = nivel.Id,
                InstitucionEducativaId = inst.Id, Carrera = "C", Titulo = "T", FechaObtencion = new(2025, 1, 1), NumeroTituloRegistro = "1",
                FechaReconocimiento = new DateOnly(2026, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            db.Capacitaciones.Add(new Capacitacion
            {
                InstitucionId = b.Inst, PersonaId = b.PersonaId, EstadoVerificacion = EstadoVerificacion.Verificado, Nombre = "Curso", Modalidad = ModalidadCapacitacion.Aprovechamiento,
                Horas = 80, FechaInicio = new(2025, 1, 1), FechaReconocimiento = new DateOnly(2026, 2, 1), FechaVencimiento = new DateOnly(2031, 1, 31),
                FechaCreacion = DateTimeOffset.UtcNow,
            });
            // No verificada y sin FechaReconocimiento: no se siembran.
            db.Capacitaciones.Add(new Capacitacion
            {
                InstitucionId = b.Inst, PersonaId = b.PersonaId, EstadoVerificacion = EstadoVerificacion.Pendiente, Nombre = "Pend", Modalidad = ModalidadCapacitacion.Aprovechamiento,
                Horas = 40, FechaInicio = new(2025, 1, 1), FechaReconocimiento = new DateOnly(2026, 2, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            db.Capacitaciones.Add(new Capacitacion
            {
                InstitucionId = b.Inst, PersonaId = b.PersonaId, EstadoVerificacion = EstadoVerificacion.Verificado, Nombre = "SinFecha", Modalidad = ModalidadCapacitacion.Aprovechamiento,
                Horas = 40, FechaInicio = new(2025, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await using var dbS = b.D.Admin();
        var s = new SembradorReconocimientosExistentes(dbS, new ReconocimientoRepositorio(dbS));
        var r = await s.SembrarAsync(b.Inst, Hoy, default);
        Assert.Equal(2, r.Creados);

        await using var db2 = b.D.Admin();
        var recs = await db2.Reconocimientos.Where(x => x.InstitucionId == b.Inst).ToListAsync();
        Assert.Equal(2, recs.Count);
        Assert.All(recs, x => { Assert.Equal(OrigenReconocimiento.Local, x.Origen); Assert.NotNull(x.AtestadoId); Assert.Equal(1500m, x.ValorPuntoSnapshot); });
        var cap = recs.Single(x => x.AtestadoTipo == "Capacitacion");
        Assert.Equal(2m, cap.Puntos);
        Assert.Equal(new DateOnly(2031, 1, 31), cap.UltimoDiaPago);
        var grado = recs.Single(x => x.AtestadoTipo == "GradoAcademico");
        Assert.Equal(6m, grado.Puntos);
        Assert.Equal(new DateOnly(2030, 12, 31), grado.UltimoDiaPago);

        // Idempotente.
        await using var dbS2 = b.D.Admin();
        var r2 = await new SembradorReconocimientosExistentes(dbS2, new ReconocimientoRepositorio(dbS2)).SembrarAsync(b.Inst, Hoy, default);
        Assert.Equal(0, r2.Creados);
        Assert.Equal(2, r2.Existentes);
    }

    [Fact]
    public async Task Migracion_guarda_anti_inyeccion_csv()
    {
        var b = await Preparar("mig-inyeccion");
        var csv = Csv(
            $"{b.Cedula},=HYPERLINK(\"http://x\"),Licenciatura,6,2025-03-01,,no,Res 1,no,Migrado",
            $"{b.Cedula},+cmd,Licenciatura,6,2025-03-01,,no,@Res,no,Migrado");
        await using var db = b.D.Admin();
        var r = await Imp(db).ProcesarAsync(b.Inst, csv, Hoy, aplicar: true, default);
        Assert.Equal(2, r.Errores.Count);
        Assert.Equal(0, r.Creados);
        await using var db2 = b.D.Admin();
        Assert.Equal(0, await db2.Reconocimientos.CountAsync(x => x.InstitucionId == b.Inst));
    }

    [Fact]
    public async Task Migracion_concilia_puntos_contra_planilla()
    {
        var b = await Preparar("mig-concilia");
        await using (var db = b.D.Admin())
            await Imp(db).ProcesarAsync(b.Inst, Csv(
                $"{b.Cedula},A,Licenciatura,6,2026-01-01,,no,R1,no,Migrado",
                $"{b.Cedula},B,Licenciatura,2,2026-02-01,,no,R2,no,Migrado"), Hoy, true, default);
        await using var db2 = b.D.Admin();
        var imp = Imp(db2);
        var igual = await imp.ConciliarAsync(b.Inst, $"cedula,puntos_planilla\r\n{b.Cedula},8\r\n", default);
        Assert.Empty(igual.Diferencias);
        var dif = await imp.ConciliarAsync(b.Inst, $"cedula,puntos_planilla\r\n{b.Cedula},10\r\n7-7777,3\r\n", default);
        Assert.Equal(2, dif.Diferencias.Count);
        var d1 = dif.Diferencias.Single(x => x.Cedula == b.Cedula);
        Assert.Equal(8m, d1.PuntosGente360);
        Assert.Equal(10m, d1.PuntosPlanilla);
        Assert.Equal(-2m, d1.Diferencia);
        Assert.Contains(dif.Diferencias, x => x.Cedula == "7-7777" && x.PuntosGente360 == 0m);
    }

    [Fact]
    public async Task Endpoint_validar_no_guarda_y_exige_carrera_gestionar()
    {
        var b = await Preparar("mig-http");
        var sin = await b.D.Usuario(b.Inst, "sin@mig-http.test", permisos: ("carrera", "configurar"));
        var con = await b.D.Usuario(b.Inst, "con@mig-http.test", permisos: ("carrera", "gestionar"));
        var csv = Csv($"{b.Cedula},Licenciatura UCR,Licenciatura,6,2025-03-01,,no,Res 1,no,Migrado");

        static MultipartFormDataContent Forma(string csv)
        {
            var f = new MultipartFormDataContent();
            f.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "archivo", "puntos.csv");
            return f;
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await b.D.Cliente(sin, b.Inst).PostAsync("/carrera/migracion/validar", Forma(csv))).StatusCode);

        var c = b.D.Cliente(con, b.Inst);
        var v = await c.PostAsync("/carrera/migracion/validar", Forma(csv));
        Assert.Equal(HttpStatusCode.OK, v.StatusCode);
        var j = await v.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, j.GetProperty("validas").GetInt32());
        Assert.Equal(0, j.GetProperty("creados").GetInt32());
        await using (var db = b.D.Admin()) Assert.Equal(0, await db.Reconocimientos.CountAsync(x => x.InstitucionId == b.Inst));

        var a = await c.PostAsync("/carrera/migracion/aplicar", Forma(csv));
        Assert.Equal(HttpStatusCode.OK, a.StatusCode);
        Assert.Equal(1, (await a.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("creados").GetInt32());
    }
}
