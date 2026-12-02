using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Incapacidades;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Vista de jefatura (Inc 10): proximos vencimientos (nombramientos a plazo fijo e incapacidades) acotados a la poblacion propia.</summary>
public class EquipoVencimientosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record NombVenc(long PersonaId, string PersonaNombre, string Puesto, long? UnidadId, DateOnly VigenciaHasta);
    private record IncVenc(long PersonaId, string PersonaNombre, long? UnidadId, DateOnly FechaFin, string TipoNombre);
    private record Venc(List<NombVenc> Nombramientos, List<IncVenc> Incapacidades);

    private sealed record Mundo(long Inst, long Ti, long Rh, long PJefe, long PTi, long PRh);

    // Mismo calculo que RelojCR (UTC-6 fijo); el margen de los casos (5/10/40/90 dias) tolera un cambio de dia en medio de la prueba.
    private static DateOnly Hoy() => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)).DateTime);

    private static async Task<long> NuevaUnidad(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> NuevaPersona(DatosTenant d, long inst, string numero, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task Nombrar(DatosTenant d, long inst, long persona, long? unidad, Condicion cond, DateOnly? hasta)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = "C", Jornada = "J", Condicion = cond,
            UnidadId = unidad, VigenciaDesde = new DateOnly(2020, 1, 1), VigenciaHasta = hasta, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<long> NuevoTipo(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var t = new TipoIncapacidad { InstitucionId = inst, Nombre = "Enfermedad", Codigo = "ENF" };
        db.TiposIncapacidad.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static async Task Incapacitar(DatosTenant d, long inst, long persona, long tipo, DateOnly fin, EstadoIncapacidad estado)
    {
        await using var db = d.Admin();
        db.Incapacidades.Add(new Incapacidad
        {
            InstitucionId = inst, PersonaId = persona, TipoIncapacidadId = tipo, Boleta = "B" + persona + "-" + fin.DayNumber + "-" + estado,
            FechaInicio = fin.AddDays(-3), FechaFin = fin, Dias = 4, Estado = estado, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    // TI (jefe + funcionario) y RH aparte. Vencimientos en distintos rangos y en ambas unidades.
    private static async Task<(DatosTenant D, Mundo M, HttpClient Jefe)> Armar(PostgresFixture pg, string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var ti = await NuevaUnidad(d, inst, "TI");
        var rh = await NuevaUnidad(d, inst, "RH");
        var pJefe = await NuevaPersona(d, inst, codigo + "-1", ti);
        var pTi = await NuevaPersona(d, inst, codigo + "-2", ti);
        var pRh = await NuevaPersona(d, inst, codigo + "-3", rh);
        var hoy = Hoy();
        // Nombramientos: TI plazo fijo en 10 y 90 dias; TI propiedad (no cuenta); TI plazo fijo ya vencido; RH plazo fijo en 10.
        await Nombrar(d, inst, pTi, ti, Condicion.PlazoFijo, hoy.AddDays(10));
        await Nombrar(d, inst, pJefe, ti, Condicion.PlazoFijo, hoy.AddDays(90));
        await Nombrar(d, inst, await NuevaPersona(d, inst, codigo + "-4", ti), ti, Condicion.Propiedad, hoy.AddDays(5));
        await Nombrar(d, inst, await NuevaPersona(d, inst, codigo + "-5", ti), ti, Condicion.PlazoFijo, hoy.AddDays(-2));
        await Nombrar(d, inst, pRh, rh, Condicion.PlazoFijo, hoy.AddDays(10));
        // Incapacidades: TI registrada en 5 dias; TI anulada en 5; TI registrada en 40; RH registrada en 5.
        var tipo = await NuevoTipo(d, inst);
        await Incapacitar(d, inst, pTi, tipo, hoy.AddDays(5), EstadoIncapacidad.Registrada);
        await Incapacitar(d, inst, pJefe, tipo, hoy.AddDays(5), EstadoIncapacidad.Anulada);
        await Incapacitar(d, inst, pJefe, tipo, hoy.AddDays(40), EstadoIncapacidad.Registrada);
        await Incapacitar(d, inst, pRh, tipo, hoy.AddDays(5), EstadoIncapacidad.Registrada);
        var jefe = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@" + codigo + ".test", pJefe, ("personas", "ver")), inst);
        return (d, new Mundo(inst, ti, rh, pJefe, pTi, pRh), jefe);
    }

    [Fact]
    public async Task Nombramientos_plazo_fijo_en_rango_y_en_la_poblacion()
    {
        var (_, m, jefe) = await Armar(pg, "ev-nomb");
        var v = (await jefe.GetFromJsonAsync<Venc>("/equipo/vencimientos"))!;

        var n = Assert.Single(v.Nombramientos); // ni el de 90 dias, ni el vencido, ni propiedad, ni el de RH
        Assert.Equal(m.PTi, n.PersonaId);
        Assert.Equal(Hoy().AddDays(10), n.VigenciaHasta);
        Assert.Equal(m.Ti, n.UnidadId);
        Assert.Equal("P", n.Puesto);
        Assert.False(string.IsNullOrWhiteSpace(n.PersonaNombre));
    }

    [Fact]
    public async Task Incapacidades_registradas_en_rango_y_en_la_poblacion()
    {
        var (_, m, jefe) = await Armar(pg, "ev-inc");
        var v = (await jefe.GetFromJsonAsync<Venc>("/equipo/vencimientos"))!;

        var i = Assert.Single(v.Incapacidades); // ni la anulada, ni la de 40 dias, ni la de RH
        Assert.Equal(m.PTi, i.PersonaId);
        Assert.Equal(Hoy().AddDays(5), i.FechaFin);
        Assert.Equal("Enfermedad", i.TipoNombre);
        Assert.Equal(m.Ti, i.UnidadId);
    }

    [Fact]
    public async Task Dias_respeta_el_parametro_y_se_valida()
    {
        var (_, m, jefe) = await Armar(pg, "ev-dias");

        var corto = (await jefe.GetFromJsonAsync<Venc>("/equipo/vencimientos?dias=7"))!;
        Assert.Empty(corto.Nombramientos);                                  // el de 10 dias queda fuera
        Assert.Equal(m.PTi, Assert.Single(corto.Incapacidades).PersonaId); // el de 5 dias entra

        var largo = (await jefe.GetFromJsonAsync<Venc>("/equipo/vencimientos?dias=120"))!;
        Assert.Equal(2, largo.Nombramientos.Count);                         // 10 y 90 dias
        Assert.Equal(2, largo.Incapacidades.Count);                         // 5 y 40 dias
        Assert.Equal(largo.Nombramientos.Select(x => x.VigenciaHasta).Order(), largo.Nombramientos.Select(x => x.VigenciaHasta));
        Assert.Equal(largo.Incapacidades.Select(x => x.FechaFin).Order(), largo.Incapacidades.Select(x => x.FechaFin));

        foreach (var malo in new[] { 0, -1, 366 })
            Assert.Equal(HttpStatusCode.BadRequest, (await jefe.GetAsync("/equipo/vencimientos?dias=" + malo)).StatusCode);
    }

    [Fact]
    public async Task Aislamiento_alcance_y_vacio()
    {
        var (d, m, _) = await Armar(pg, "ev-aisl-a");
        var (_, _, jefeB) = await Armar(pg, "ev-aisl-b");

        var vb = (await jefeB.GetFromJsonAsync<Venc>("/equipo/vencimientos"))!;
        Assert.DoesNotContain(vb.Nombramientos, x => x.PersonaId == m.PTi || x.PersonaId == m.PRh);
        Assert.DoesNotContain(vb.Incapacidades, x => x.PersonaId == m.PTi || x.PersonaId == m.PRh);
        Assert.Single(vb.Nombramientos);
        Assert.Single(vb.Incapacidades);

        // Alcance total ve ambas unidades de su institucion (TI y RH), no la otra institucion.
        var admin = d.Cliente(await d.Usuario(m.Inst, "adm@ev-aisl-a.test", admin: true), m.Inst);
        var t = (await admin.GetFromJsonAsync<Venc>("/equipo/vencimientos"))!;
        Assert.Equal(2, t.Nombramientos.Count);
        Assert.Equal(2, t.Incapacidades.Count);

        var sinEquipo = d.Cliente(await d.UsuarioPoblacion(m.Inst, "x@ev-aisl-a.test", null, ("personas", "ver")), m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinEquipo.GetAsync("/equipo/vencimientos")).StatusCode);
    }
}
