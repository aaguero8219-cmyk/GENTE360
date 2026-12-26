using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Carrera;

/// <summary>Inc 27 Task 24: simulador de puntos (POST /carrera/simular). Solo lee y calcula: no persiste ni es un reconocimiento.</summary>
public class SimuladorTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record CursoIn(string Modalidad, decimal Horas, string? Nombre = null);
    private record GradoIn(string Nivel, string? Origen = null, bool? EsRequisitoDelPuesto = null, string? Nombre = null);
    private record SimularIn(long? PersonaId, string? Tipo, DateOnly? FechaRecibo, List<CursoIn>? Cursos, List<GradoIn>? Grados);
    private record LineaOut(string AtestadoTipo, string Nombre, decimal Puntos, decimal HorasSobrantes, string? Causa, DateOnly? Rige, DateOnly? UltimoDiaPago);
    private record SaldoOut(string Modalidad, decimal HorasSobrantes);
    private record SimOut(bool EsSimulacion, bool NoEsReconocimiento, string Aviso, long PersonaId, string Tipo, decimal Puntos, decimal ValorPunto, decimal Proporcion,
        decimal MontoReferenciaMensual, DateOnly? Rige, DateOnly? Vencimiento, List<SaldoOut> Saldo, List<LineaOut> Lineas);

    private static async Task<(DatosTenant D, long Inst, long Persona)> Preparar(PostgresFixture pg, string sufijo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("sim-" + sufijo);
        await using var db = d.Admin();
        var persona = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "sim-" + sufijo, Nombre = "N", PrimerApellido = "A",
            Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(persona);
        db.ValoresPuntoCarrera.Add(new ValorPuntoCarrera { InstitucionId = inst, Monto = 2273m, Resolucion = "R", VigenteDesde = new(2000, 1, 1) });
        foreach (var (tipo, puntos, horas) in new (string, decimal?, decimal?)[] { ("Aprovechamiento", null, 40m), ("Participacion", null, 80m), ("Maestria", 10m, null), ("Licenciatura", 5m, null), ("LicenciaturaIndependiente", 8m, null) })
            db.ReglasCarrera.Add(new ReglaCarrera { InstitucionId = inst, Regimen = RegimenCarrera.AutoridadPresupuestaria, TipoAtestado = tipo, PuntosPorUnidad = puntos, HorasPorPunto = horas, MaxPuntosPorActividad = horas is null ? null : 5m, AniosVigencia = 5, Norma = "Decreto 42945-H", VigenteDesde = new(2000, 1, 1) });
        await db.SaveChangesAsync();
        return (d, inst, persona.Id);
    }

    private static async Task<(int Atestados, int Reconocimientos, int Solicitudes, int Saldos)> Conteos(DatosTenant d)
    {
        await using var db = d.Admin();
        return (await db.Capacitaciones.CountAsync(), await db.Reconocimientos.CountAsync(), await db.Solicitudes.CountAsync(), await db.SaldosHorasCarrera.CountAsync());
    }

    [Fact]
    public async Task Simular_muestra_puntos_saldo_rige_y_vencimiento()
    {
        var (d, inst, persona) = await Preparar(pg, "ok");
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "u@sim-ok.test", persona), inst);

        // Aprovechamiento 100 h = 2 puntos (40 h/punto) y 20 h de saldo; maestria 10 puntos. Recibo abril -> ajuste rige 1 jul 2026; 5 anios -> 30 jun 2031.
        var r = await cli.PostAsJsonAsync("/carrera/simular", new SimularIn(null, "Ajuste", new DateOnly(2026, 4, 10),
            [new CursoIn("Aprovechamiento", 100m)], [new GradoIn("Maestr\u00eda")]));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<SimOut>())!;

        Assert.Equal(12m, s.Puntos);
        Assert.Equal(2273m, s.ValorPunto);
        Assert.Equal(12m * 2273m, s.MontoReferenciaMensual);
        Assert.Equal(new DateOnly(2026, 7, 1), s.Rige);
        Assert.Equal(new DateOnly(2031, 6, 30), s.Vencimiento);
        var saldo = Assert.Single(s.Saldo);
        Assert.Equal("Aprovechamiento", saldo.Modalidad);
        Assert.Equal(20m, saldo.HorasSobrantes);
        Assert.Equal(2, s.Lineas.Count);
        Assert.Contains(s.Lineas, l => l.AtestadoTipo == "GradoAcademico" && l.Puntos == 10m);
        Assert.Contains(s.Lineas, l => l.AtestadoTipo == "Capacitacion" && l.Puntos == 2m && l.HorasSobrantes == 20m);
    }

    [Fact]
    public async Task Simular_aclara_que_no_es_reconocimiento()
    {
        var (d, inst, persona) = await Preparar(pg, "nr");
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "u@sim-nr.test", persona), inst);
        var antes = await Conteos(d);

        var r = await cli.PostAsJsonAsync("/carrera/simular", new SimularIn(null, null, null, [new CursoIn("Participacion", 160m)], [new GradoIn("Licenciatura", "Independiente")]));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<SimOut>())!;

        Assert.True(s.EsSimulacion);
        Assert.True(s.NoEsReconocimiento);
        Assert.Contains("NO es un reconocimiento", s.Aviso);
        Assert.Equal(10m, s.Puntos); // participacion 160 h / 80 = 2 + licenciatura independiente 8
        // Nada se persiste: ni cursos, ni reconocimientos, ni solicitudes, ni saldos.
        Assert.Equal(antes, await Conteos(d));
    }

    [Fact]
    public async Task Simular_encadena_el_saldo_de_horas_entre_cursos_de_la_misma_modalidad()
    {
        var (d, inst, persona) = await Preparar(pg, "saldo");
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "u@sim-saldo.test", persona), inst);

        var s = (await (await cli.PostAsJsonAsync("/carrera/simular", new SimularIn(null, null, null,
            [new CursoIn("Aprovechamiento", 50m, "A"), new CursoIn("Aprovechamiento", 70m, "B")], null))).Content.ReadFromJsonAsync<SimOut>())!;

        Assert.Equal(1m, s.Lineas.Single(l => l.Nombre == "A").Puntos);   // 50 h -> 1 punto, quedan 10 h
        Assert.Equal(10m, s.Lineas.Single(l => l.Nombre == "A").HorasSobrantes);
        Assert.Equal(2m, s.Lineas.Single(l => l.Nombre == "B").Puntos);   // 70 + 10 = 80 h -> 2 puntos
        Assert.Equal(0m, Assert.Single(s.Saldo).HorasSobrantes);
        Assert.Equal(3m, s.Puntos);
    }

    [Fact]
    public async Task Simular_aplica_el_tope_total_de_capacitacion_y_no_da_rige_a_lineas_sin_puntos()
    {
        var (d, inst, persona) = await Preparar(pg, "tope");
        await using (var db = d.Admin())
        {
            await db.ReglasCarrera.Where(r => r.InstitucionId == inst && r.TipoAtestado == "Aprovechamiento").ExecuteUpdateAsync(u => u.SetProperty(r => r.TopeTotalCapacitacion, 3m));
        }
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "u@sim-tope.test", persona), inst);

        var s = (await (await cli.PostAsJsonAsync("/carrera/simular", new SimularIn(null, null, new DateOnly(2026, 4, 10),
            [new CursoIn("Aprovechamiento", 130m, "A"), new CursoIn("Aprovechamiento", 80m, "B")], [new GradoIn("Maestr\u00eda", null, true, "Req")]))).Content.ReadFromJsonAsync<SimOut>())!;

        Assert.Equal(3m, s.Lineas.Single(l => l.Nombre == "A").Puntos);
        var b = s.Lineas.Single(l => l.Nombre == "B");
        Assert.Equal(0m, b.Puntos);                       // tope agotado
        Assert.Contains("tope total", b.Causa);
        Assert.Null(b.Rige); Assert.Null(b.UltimoDiaPago);
        var g = s.Lineas.Single(l => l.Nombre == "Req");  // titulo requisito del puesto: 0 puntos, sin rige ni vencimiento
        Assert.Equal(0m, g.Puntos); Assert.Null(g.Rige); Assert.Null(g.UltimoDiaPago);
        Assert.Equal(3m, s.Puntos);
    }

    [Fact]
    public async Task Simular_de_otra_persona_exige_permiso_y_alcance_y_valida_la_entrada()
    {
        var (d, inst, persona) = await Preparar(pg, "perm");
        long otra;
        await using (var db = d.Admin())
        {
            var p = new Persona { InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "sim-perm-otra", Nombre = "O", PrimerApellido = "A",
                Estado = EstadoPersona.Activo, FechaIngreso = new(2010, 1, 1), FechaBaseAntiguedad = new(2010, 1, 1), FechaCreacion = DateTimeOffset.UtcNow };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            otra = p.Id;
        }
        var cli = d.Cliente(await d.UsuarioPoblacion(inst, "u@sim-perm.test", persona), inst);
        var cursos = new List<CursoIn> { new("Participacion", 80m) };

        // Otra persona sin carrera.ver: 403.
        Assert.Equal(HttpStatusCode.Forbidden, (await cli.PostAsJsonAsync("/carrera/simular", new SimularIn(otra, null, null, cursos, null))).StatusCode);
        // Con carrera.ver y alcance total (sin unidad restringida) simula a la otra persona.
        var admin = d.Cliente(await d.Usuario(inst, "adm@sim-perm.test", true), inst);
        var ok = await admin.PostAsJsonAsync("/carrera/simular", new SimularIn(otra, null, null, cursos, null));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(otra, (await ok.Content.ReadFromJsonAsync<SimOut>())!.PersonaId);
        // Persona inexistente: 404.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/carrera/simular", new SimularIn(otra + 99999, null, null, cursos, null))).StatusCode);
        // Entrada invalida: 400 sin atestados, modalidad desconocida, licenciatura sin origen.
        Assert.Equal(HttpStatusCode.BadRequest, (await cli.PostAsJsonAsync("/carrera/simular", new SimularIn(null, null, null, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cli.PostAsJsonAsync("/carrera/simular", new SimularIn(null, null, null, [new CursoIn("Otra", 10m)], null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cli.PostAsJsonAsync("/carrera/simular", new SimularIn(null, null, null, null, [new GradoIn("Licenciatura")]))).StatusCode);
    }
}
