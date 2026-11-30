using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Infraestructura.Incapacidades;
using Microsoft.EntityFrameworkCore;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Repos de incapacidades ejercidos con el rol de la app (RLS real) + CHECK relajado del periodo.</summary>
public class IncapacidadesRepositorioTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static TipoIncapacidad Tipo(long inst, string codigo, bool cuenta = false) => new()
    {
        InstitucionId = inst, Nombre = "Tipo " + codigo, Codigo = codigo, Emisora = EmisoraIncapacidad.CCSS,
        PorcentajeSubsidio = 60m, DiasComplemento = 3, CuentaAntiguedad = cuenta,
    };

    private static Incapacidad Inc(long inst, long persona, long tipo, DateOnly ini, DateOnly fin, string boleta = "B-1") => new()
    {
        InstitucionId = inst, PersonaId = persona, TipoIncapacidadId = tipo, Boleta = boleta, FechaInicio = ini, FechaFin = fin,
        Dias = fin.DayNumber - ini.DayNumber + 1, CreadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
    };

    private static PeriodoNoComputable Periodo(long inst, long persona, DateOnly desde, DateOnly? hasta) => new()
    {
        InstitucionId = inst, PersonaId = persona, Tipo = TipoPeriodoNoComputable.Incapacidad, Desde = desde, Hasta = hasta,
        FechaCreacion = DateTimeOffset.UtcNow,
    };

    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string sufijo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = "U-" + sufijo, Nombre = "U" + sufijo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "inc-" + sufijo,
            Nombre = "Ana", PrimerApellido = "Mora", Estado = EstadoPersona.Activo, UnidadId = u.Id,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    [Fact]
    public async Task Tipo_crud_y_desactivar_no_borra()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("inc-tipo");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new TipoIncapacidadRepositorio(db);

        var id = await repo.CrearAsync(Tipo(inst, "ENF"), 1);
        await repo.CrearAsync(Tipo(inst, "RT"), 1);
        var t = (await repo.ObtenerAsync(inst, id))!;
        Assert.Equal("ENF", t.Codigo);
        Assert.Equal(EmisoraIncapacidad.CCSS, t.Emisora);
        Assert.Equal(60m, t.PorcentajeSubsidio);
        Assert.Equal(3, t.DiasComplemento);

        t.Nombre = "Cambiado";
        t.Activo = false;
        await repo.ActualizarAsync(t, 1);

        Assert.DoesNotContain(await repo.ListarAsync(inst, true), x => x.Id == id);
        Assert.Contains(await repo.ListarAsync(inst, false), x => x.Id == id && x.Nombre == "Cambiado" && !x.Activo);
    }

    [Fact]
    public async Task Agregar_con_periodo_inserta_ambos_y_enlaza()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("inc-con");
        var persona = await SembrarPersona(datos, inst, "con");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var tipos = new TipoIncapacidadRepositorio(db);
        var repo = new IncapacidadRepositorio(db);
        var tipo = await tipos.CrearAsync(Tipo(inst, "ENF"), 1);

        var ini = new DateOnly(2026, 3, 2);
        var fin = new DateOnly(2026, 3, 6);
        var inc = Inc(inst, persona, tipo, ini, fin);
        var res = await repo.AgregarAsync(inc, Periodo(inst, persona, ini, fin), 1);
        Assert.Equal(ResultadoIncapacidad.Creado, res);
        Assert.True(inc.Id > 0);
        Assert.NotNull(inc.PeriodoNoComputableId);

        await using var admin = datos.Admin();
        var periodo = await admin.PeriodosNoComputables.SingleAsync(p => p.Id == inc.PeriodoNoComputableId);
        Assert.Equal("incapacidad", periodo.Tipo);
        Assert.Equal(persona, periodo.PersonaId);
        Assert.Equal(ini, periodo.Desde);
        Assert.Equal(fin, periodo.Hasta);
        var guardada = await admin.Incapacidades.SingleAsync(x => x.Id == inc.Id);
        Assert.Equal(periodo.Id, guardada.PeriodoNoComputableId);
        Assert.Equal(EstadoIncapacidad.Registrada, guardada.Estado);
    }

    [Fact]
    public async Task Agregar_sin_periodo_solo_inserta_incapacidad()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("inc-sin");
        var persona = await SembrarPersona(datos, inst, "sin");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new IncapacidadRepositorio(db);
        var tipo = await new TipoIncapacidadRepositorio(db).CrearAsync(Tipo(inst, "ENF", cuenta: true), 1);

        var inc = Inc(inst, persona, tipo, new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 3));
        Assert.Equal(ResultadoIncapacidad.Creado, await repo.AgregarAsync(inc, null, 1));
        Assert.Null(inc.PeriodoNoComputableId);

        await using var admin = datos.Admin();
        Assert.False(await admin.PeriodosNoComputables.AnyAsync(p => p.InstitucionId == inst && p.PersonaId == persona));
        Assert.True(await admin.Incapacidades.AnyAsync(x => x.Id == inc.Id));
    }

    [Fact]
    public async Task Agregar_valida_persona_y_tipo()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("inc-val");
        var persona = await SembrarPersona(datos, inst, "val");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new IncapacidadRepositorio(db);
        var tipo = await new TipoIncapacidadRepositorio(db).CrearAsync(Tipo(inst, "ENF"), 1);
        var d = new DateOnly(2026, 5, 1);

        Assert.Equal(ResultadoIncapacidad.PersonaInexistente, await repo.AgregarAsync(Inc(inst, 999999, tipo, d, d), null, 1));
        Assert.Equal(ResultadoIncapacidad.TipoInvalido, await repo.AgregarAsync(Inc(inst, persona, 999999, d, d), null, 1));
    }

    [Fact]
    public async Task Anular_marca_auditoria_y_borra_periodo()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("inc-anu");
        var persona = await SembrarPersona(datos, inst, "anu");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new IncapacidadRepositorio(db);
        var tipo = await new TipoIncapacidadRepositorio(db).CrearAsync(Tipo(inst, "ENF"), 1);
        var ini = new DateOnly(2026, 6, 1);
        var fin = new DateOnly(2026, 6, 10);
        var inc = Inc(inst, persona, tipo, ini, fin);
        await repo.AgregarAsync(inc, Periodo(inst, persona, ini, fin), 1);
        var periodoId = inc.PeriodoNoComputableId!.Value;

        var cargada = (await repo.ObtenerAsync(inst, inc.Id))!;
        await repo.AnularAsync(cargada, 7, "Error de captura");

        await using var admin = datos.Admin();
        var g = await admin.Incapacidades.SingleAsync(x => x.Id == inc.Id);
        Assert.Equal(EstadoIncapacidad.Anulada, g.Estado);
        Assert.Equal(7, g.AnuladaPor);
        Assert.NotNull(g.FechaAnulacion);
        Assert.Equal("Error de captura", g.MotivoAnulacion);
        Assert.Null(g.PeriodoNoComputableId);
        Assert.False(await admin.PeriodosNoComputables.AnyAsync(p => p.Id == periodoId));
    }

    [Fact]
    public async Task Listar_filtra_por_institucion_y_persona()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("inc-lis");
        var p1 = await SembrarPersona(datos, inst, "lis1");
        var p2 = await SembrarPersona(datos, inst, "lis2");
        await using var db = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var repo = new IncapacidadRepositorio(db);
        var tipo = await new TipoIncapacidadRepositorio(db).CrearAsync(Tipo(inst, "ENF"), 1);
        var d = new DateOnly(2026, 7, 1);
        await repo.AgregarAsync(Inc(inst, p1, tipo, d, d, "A"), null, 1);
        await repo.AgregarAsync(Inc(inst, p1, tipo, d.AddDays(10), d.AddDays(11), "B"), null, 1);
        await repo.AgregarAsync(Inc(inst, p2, tipo, d, d, "C"), null, 1);

        var l1 = await repo.ListarDePersonaAsync(inst, p1);
        Assert.Equal(2, l1.Count);
        Assert.All(l1, x => Assert.Equal(p1, x.PersonaId));
        Assert.Single(await repo.ListarDePersonaAsync(inst, p2));
    }

    [Fact]
    public async Task Check_periodo_acepta_licencia_e_incapacidad_y_rechaza_otros()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("inc-chk");
        var persona = await SembrarPersona(datos, inst, "chk");
        var d = new DateOnly(2026, 8, 1);

        foreach (var ok in new[] { TipoPeriodoNoComputable.LicenciaSinGoce, TipoPeriodoNoComputable.Incapacidad })
        {
            await using var db = datos.Admin();
            db.PeriodosNoComputables.Add(new PeriodoNoComputable { InstitucionId = inst, PersonaId = persona, Tipo = ok, Desde = d, Hasta = d, FechaCreacion = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        await using var malo = datos.Admin();
        malo.PeriodosNoComputables.Add(new PeriodoNoComputable { InstitucionId = inst, PersonaId = persona, Tipo = "vacaciones", Desde = d, Hasta = d, FechaCreacion = DateTimeOffset.UtcNow });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => malo.SaveChangesAsync());
        Assert.Contains("23514", ex.InnerException?.Data["SqlState"]?.ToString() ?? "");
    }

    [Fact]
    public async Task Rls_aisla_tipos_e_incapacidades_entre_instituciones()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("inc-rls-a");
        var b = await datos.Institucion("inc-rls-b");
        var pa = await SembrarPersona(datos, a, "rlsa");
        await using var dbA = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = a });
        var tipoA = await new TipoIncapacidadRepositorio(dbA).CrearAsync(Tipo(a, "ENF"), 1);
        var d = new DateOnly(2026, 9, 1);
        var incA = Inc(a, pa, tipoA, d, d);
        await new IncapacidadRepositorio(dbA).AgregarAsync(incA, null, 1);

        await using var dbB = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = b });
        Assert.Empty(await dbB.TiposIncapacidad.ToListAsync());
        Assert.Empty(await dbB.Incapacidades.ToListAsync());
        Assert.Null(await new TipoIncapacidadRepositorio(dbB).ObtenerAsync(a, tipoA));
        Assert.Null(await new IncapacidadRepositorio(dbB).ObtenerAsync(a, incA.Id));
        Assert.Empty(await new IncapacidadRepositorio(dbB).ListarDePersonaAsync(a, pa));
        Assert.Single(await dbA.TiposIncapacidad.ToListAsync());
    }
}
