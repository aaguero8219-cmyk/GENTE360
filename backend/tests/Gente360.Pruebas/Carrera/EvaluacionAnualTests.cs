using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Infraestructura.Carrera;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 17: evaluacion anual y salario de referencia (carga CSV, regla de Muy Bueno, aislamiento RLS).</summary>
public class EvaluacionAnualTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 12, 25);

    private static async Task<long> Persona(DatosTenant d, long inst, string ced)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = ced, Nombre = "N", PrimerApellido = "A",
            Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    [Fact]
    public async Task Evaluacion_csv_informa_errores_por_fila()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ev-csv");
        var pid = await Persona(d, inst, "ev-1");
        var csv = "cedula,anio,calificacion,fuente,justificacion_excepcion\r\n" +
                  "ev-1,2025,Muy Bueno,RH,\r\n" +
                  "no-existe,2025,Bueno,RH,\r\n" +
                  "ev-1,2024,Sobresaliente,RH,\r\n" +
                  "ev-1,abc,Bueno,RH,\r\n" +
                  "=ev-1,2023,Bueno,RH,\r\n" +
                  "ev-1,2025,Muy Bueno,RH,\r\n" +
                  "ev-1,2025,Regular,RH,\r\n";
        await using var db = d.Admin();
        var r = await new ImportadorEvaluacionSalario(db).CargarEvaluacionesAsync(inst, csv);

        Assert.Equal(1, r.Creados);
        Assert.Equal(1, r.Existentes);
        Assert.Equal(new[] { 2, 3, 4, 5, 7 }, r.Errores.Select(e => e.Fila).ToArray());
        Assert.Contains("f\u00f3rmula", r.Errores.Single(e => e.Fila == 5).Mensaje);
        await using var db2 = d.Admin();
        var e = await db2.EvaluacionesAnuales.SingleAsync(x => x.PersonaId == pid);
        Assert.Equal(CalificacionEvaluacion.MuyBueno, e.Calificacion);
    }

    [Fact]
    public async Task Calificacion_inferior_a_muy_bueno_impide_ajuste_el_ano_siguiente()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ev-regla");
        var buena = await Persona(d, inst, "r-1");
        var regular = await Persona(d, inst, "r-2");
        var conExcepcion = await Persona(d, inst, "r-3");
        var sinEval = await Persona(d, inst, "r-4");
        await using (var db = d.Admin())
        {
            db.EvaluacionesAnuales.AddRange(
                new EvaluacionAnual { InstitucionId = inst, PersonaId = buena, Anio = 2025, Calificacion = CalificacionEvaluacion.MuyBueno, Fuente = "t" },
                new EvaluacionAnual { InstitucionId = inst, PersonaId = regular, Anio = 2025, Calificacion = CalificacionEvaluacion.Bueno, Fuente = "t" },
                new EvaluacionAnual { InstitucionId = inst, PersonaId = conExcepcion, Anio = 2025, Calificacion = CalificacionEvaluacion.Regular, Fuente = "t", JustificacionExcepcion = "Incapacidad prolongada" });
            await db.SaveChangesAsync();
        }
        await using var q = d.Admin();
        Assert.True((await ConsultaEvaluacionSalario.PermiteAjusteAsync(q, inst, buena, 2026)).Permite);
        var no = await ConsultaEvaluacionSalario.PermiteAjusteAsync(q, inst, regular, 2026);
        Assert.False(no.Permite);
        Assert.Contains("Muy Bueno", no.Motivo);
        Assert.True((await ConsultaEvaluacionSalario.PermiteAjusteAsync(q, inst, conExcepcion, 2026)).Permite);
        Assert.False((await ConsultaEvaluacionSalario.PermiteAjusteAsync(q, inst, sinEval, 2026)).Permite);
        // La evaluacion de 2025 no habilita el ajuste de 2027.
        Assert.False((await ConsultaEvaluacionSalario.PermiteAjusteAsync(q, inst, buena, 2027)).Permite);
    }

    [Fact]
    public async Task Salario_csv_valida_y_el_vigente_es_el_de_mayor_fecha_de_corte()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sal-csv");
        var pid = await Persona(d, inst, "s-1");
        var csv = "cedula,salario_compuesto_total,fecha_corte,fuente\r\n" +
                  "s-1,900000.50,2026-06-30,planilla\r\n" +
                  "s-1,950000,2026-11-30,planilla\r\n" +
                  "s-1,-5,2026-11-30,planilla\r\n" +
                  "s-1,950000,2027-01-31,planilla\r\n" +
                  "s-1,950000,30/11/2026,planilla\r\n";
        await using var db = d.Admin();
        var r = await new ImportadorEvaluacionSalario(db).CargarSalariosAsync(inst, csv, Hoy);
        Assert.Equal(2, r.Creados);
        Assert.Equal(new[] { 3, 4, 5 }, r.Errores.Select(e => e.Fila).ToArray());
        await using var q = d.Admin();
        var vig = await ConsultaEvaluacionSalario.VigenteAsync(q, inst, pid);
        Assert.Equal(950000m, vig!.SalarioCompuestoTotal);
        Assert.False(vig.RequiereActualizar(Hoy, 6));
    }

    [Fact]
    public async Task Endpoints_csv_exigen_carrera_gestionar_y_cargan()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ev-http");
        await Persona(d, inst, "h-1");
        var sin = d.Cliente(await d.Usuario(inst, "sin@ev-http.test", permisos: ("carrera", "ver")), inst);
        var con = d.Cliente(await d.Usuario(inst, "con@ev-http.test", permisos: ("carrera", "gestionar")), inst);
        static MultipartFormDataContent Forma(string csv)
        {
            var f = new MultipartFormDataContent();
            f.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "archivo", "x.csv");
            return f;
        }
        var ev = "cedula,anio,calificacion\r\nh-1,2025,Excelente\r\n";
        var sal = "cedula,salario_compuesto_total,fecha_corte\r\nh-1,100000,2026-12-01\r\n";
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.PostAsync("/carrera/evaluaciones/cargar", Forma(ev))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.PostAsync("/carrera/salario-referencia/cargar", Forma(sal))).StatusCode);
        var a = await con.PostAsync("/carrera/evaluaciones/cargar", Forma(ev));
        Assert.Equal(HttpStatusCode.OK, a.StatusCode);
        Assert.Equal(1, (await a.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("creados").GetInt32());
        var b = await con.PostAsync("/carrera/salario-referencia/cargar", Forma(sal));
        Assert.Equal(HttpStatusCode.OK, b.StatusCode);
        Assert.Equal(1, (await b.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("creados").GetInt32());
    }

    [Fact]
    public async Task Evaluacion_y_salario_no_se_fugan_entre_instituciones_y_son_solo_insercion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("ev-fuga-a");
        var b = await d.Institucion("ev-fuga-b");
        var pa = await Persona(d, a, "f-1");
        var pb = await Persona(d, b, "f-2");
        await using (var db = d.Admin())
        {
            db.EvaluacionesAnuales.Add(new EvaluacionAnual { InstitucionId = b, PersonaId = pb, Anio = 2025, Calificacion = CalificacionEvaluacion.Bueno, Fuente = "t" });
            db.SalariosReferencia.Add(new SalarioReferencia { InstitucionId = b, PersonaId = pb, SalarioCompuestoTotal = 1m, FechaCorte = Hoy, Fuente = "t" });
            await db.SaveChangesAsync();
        }
        await using (var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a }))
        {
            Assert.Empty(await dbA.EvaluacionesAnuales.AsNoTracking().ToListAsync());
            Assert.Empty(await dbA.SalariosReferencia.AsNoTracking().ToListAsync());
            // Intento de escribir en nombre de otra institucion: RLS lo rechaza.
            dbA.EvaluacionesAnuales.Add(new EvaluacionAnual { InstitucionId = b, PersonaId = pb, Anio = 2024, Calificacion = CalificacionEvaluacion.Bueno, Fuente = "t" });
            await Assert.ThrowsAnyAsync<DbUpdateException>(() => dbA.SaveChangesAsync());
        }
        await using (var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b }))
        {
            Assert.Single(await dbB.EvaluacionesAnuales.AsNoTracking().ToListAsync());
            Assert.Single(await dbB.SalariosReferencia.AsNoTracking().ToListAsync());
            // Solo insercion: sin UPDATE ni DELETE para el rol de la app.
            await Assert.ThrowsAnyAsync<Exception>(() => dbB.Database.ExecuteSqlRawAsync("UPDATE evaluacion_anual SET fuente='x'"));
            await Assert.ThrowsAnyAsync<Exception>(() => dbB.Database.ExecuteSqlRawAsync("DELETE FROM salario_referencia"));
        }
        Assert.NotEqual(pa, pb);
    }
}
