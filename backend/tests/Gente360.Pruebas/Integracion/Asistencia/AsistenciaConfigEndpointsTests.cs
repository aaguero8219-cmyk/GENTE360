using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion.Asistencia;

/// <summary>Configuracion de jornadas y asignaciones por RH (asistencia.configurar).</summary>
public class AsistenciaConfigEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record DiaDto(string DiaSemana, bool EsLaborable, TimeOnly HoraEntrada, TimeOnly HoraSalida, TimeOnly? InicioAlmuerzo, TimeOnly? FinAlmuerzo);
    private record JornadaDto(long Id, string Nombre, string Codigo, int ToleranciaEntradaMinutos, int ToleranciaSalidaMinutos, bool Activo, List<DiaDto> Dias);
    private record AsignacionDto(long Id, long PersonaId, long JornadaId, DateOnly VigenciaDesde, DateOnly? VigenciaHasta);

    private static object[] Dias() => Enum.GetValues<DiaSemana>().Select(d => (object)new
    {
        DiaSemana = d.ToString(),
        EsLaborable = d <= DiaSemana.Viernes,
        HoraEntrada = "07:30:00",
        HoraSalida = "16:00:00",
        InicioAlmuerzo = d <= DiaSemana.Viernes ? "12:00:00" : null,
        FinAlmuerzo = d <= DiaSemana.Viernes ? "13:00:00" : null,
    }).ToArray();

    private static object AltaJornada(string codigo) => new
    {
        Nombre = "Jornada " + codigo, Codigo = codigo, ToleranciaEntradaMinutos = 10, ToleranciaSalidaMinutos = 5, Dias = Dias(),
    };

    private static async Task<long> Persona(DatosTenant d, long inst, string clave)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "cfg-" + clave,
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    [Fact]
    public async Task RH_crea_jornada_con_horario_por_dia()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cfg-crea");
        var c = d.Cliente(await d.Usuario(inst, "rh@cfg-crea.test", permisos: ("asistencia", "configurar")), inst);

        var r = await c.PostAsJsonAsync("/asistencia/config/jornadas", AltaJornada("ADM"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var creada = (await r.Content.ReadFromJsonAsync<JornadaDto>())!;
        Assert.Equal("ADM", creada.Codigo);
        Assert.Equal(7, creada.Dias.Count);

        var get = (await c.GetFromJsonAsync<JornadaDto>($"/asistencia/config/jornadas/{creada.Id}"))!;
        Assert.Equal(10, get.ToleranciaEntradaMinutos);
        var lunes = get.Dias.Single(x => x.DiaSemana == "Lunes");
        Assert.True(lunes.EsLaborable);
        Assert.Equal(new TimeOnly(12, 0), lunes.InicioAlmuerzo);
        Assert.False(get.Dias.Single(x => x.DiaSemana == "Domingo").EsLaborable);
        Assert.Contains(await c.GetFromJsonAsync<List<JornadaDto>>("/asistencia/config/jornadas") ?? [], j => j.Id == creada.Id);

        // Codigo duplicado: 409. Dias invalidos (dia repetido): 400.
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/asistencia/config/jornadas", AltaJornada("ADM"))).StatusCode);
        var repetidos = new { Nombre = "X", Codigo = "REP", ToleranciaEntradaMinutos = 0, ToleranciaSalidaMinutos = 0, Dias = Dias().Concat(Dias().Take(1)).ToArray() };
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/asistencia/config/jornadas", repetidos)).StatusCode);

        // PUT reemplaza tolerancias y horario.
        var cambio = new
        {
            Nombre = "Administrativa 2", ToleranciaEntradaMinutos = 15, ToleranciaSalidaMinutos = 0, Activo = true,
            Dias = Dias().Select(x => new { DiaSemana = ((dynamic)x).DiaSemana, EsLaborable = true, HoraEntrada = "08:00:00", HoraSalida = "17:00:00", InicioAlmuerzo = (string?)null, FinAlmuerzo = (string?)null }).ToArray(),
        };
        var put = await c.PutAsJsonAsync($"/asistencia/config/jornadas/{creada.Id}", cambio);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var tras = (await c.GetFromJsonAsync<JornadaDto>($"/asistencia/config/jornadas/{creada.Id}"))!;
        Assert.Equal(15, tras.ToleranciaEntradaMinutos);
        Assert.Equal(7, tras.Dias.Count);
        Assert.All(tras.Dias, x => Assert.Equal(new TimeOnly(8, 0), x.HoraEntrada));
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync("/asistencia/config/jornadas/999999", cambio)).StatusCode);
    }

    [Fact]
    public async Task RH_asigna_jornada_a_persona_con_vigencia()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cfg-asigna");
        var persona = await Persona(d, inst, "asigna");
        var c = d.Cliente(await d.Usuario(inst, "rh@cfg-asigna.test", permisos: ("asistencia", "configurar")), inst);
        var j = (await (await c.PostAsJsonAsync("/asistencia/config/jornadas", AltaJornada("A1"))).Content.ReadFromJsonAsync<JornadaDto>())!;

        var r = await c.PostAsJsonAsync($"/asistencia/config/personas/{persona}/jornada",
            new { JornadaId = j.Id, VigenciaDesde = "2026-01-01", VigenciaHasta = (string?)null });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var a = (await r.Content.ReadFromJsonAsync<AsignacionDto>())!;
        Assert.Equal(persona, a.PersonaId);
        Assert.Null(a.VigenciaHasta);

        // Terminar: cierra la vigencia (hasta exclusivo).
        var t = await c.PostAsJsonAsync($"/asistencia/config/personas/{persona}/jornada/terminar", new { Hasta = "2026-06-01" });
        Assert.Equal(HttpStatusCode.OK, t.StatusCode);
        Assert.Equal(new DateOnly(2026, 6, 1), (await t.Content.ReadFromJsonAsync<AsignacionDto>())!.VigenciaHasta);
        await using var db = d.Admin();
        var fila = await db.AsignacionesJornada.SingleAsync(x => x.PersonaId == persona);
        Assert.Equal(new DateOnly(2026, 6, 1), fila.VigenciaHasta);

        // Sin asignacion abierta: 404. Hasta anterior al inicio: 400. Persona o jornada inexistente: 404.
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/asistencia/config/personas/{persona}/jornada/terminar", new { Hasta = "2026-07-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/asistencia/config/personas/999999/jornada", new { JornadaId = j.Id, VigenciaDesde = "2026-01-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/asistencia/config/personas/{persona}/jornada", new { JornadaId = 999999, VigenciaDesde = "2026-07-01" })).StatusCode);
    }

    [Fact]
    public async Task Asignar_segunda_vigente_que_solapa_es_rechazado()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cfg-solapa");
        var persona = await Persona(d, inst, "solapa");
        var c = d.Cliente(await d.Usuario(inst, "rh@cfg-solapa.test", permisos: ("asistencia", "configurar")), inst);
        var j = (await (await c.PostAsJsonAsync("/asistencia/config/jornadas", AltaJornada("S1"))).Content.ReadFromJsonAsync<JornadaDto>())!;
        var url = $"/asistencia/config/personas/{persona}/jornada";

        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync(url, new { JornadaId = j.Id, VigenciaDesde = "2026-01-01", VigenciaHasta = "2026-06-01" })).StatusCode);
        // Solapa con [2026-01-01, 2026-06-01).
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(url, new { JornadaId = j.Id, VigenciaDesde = "2026-03-01" })).StatusCode);
        // Contigua (empieza el dia que el anterior termina, hasta exclusivo): permitida.
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync(url, new { JornadaId = j.Id, VigenciaDesde = "2026-06-01" })).StatusCode);
        // Rango invalido: 400.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, new { JornadaId = j.Id, VigenciaDesde = "2030-01-01", VigenciaHasta = "2029-01-01" })).StatusCode);
    }

    [Fact]
    public async Task Sin_permiso_configurar_da_403()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("cfg-403");
        var persona = await Persona(d, inst, "403");
        var c = d.Cliente(await d.Usuario(inst, "otro@cfg-403.test", permisos: ("asistencia", "ver")), inst);

        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/asistencia/config/jornadas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/asistencia/config/jornadas/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/asistencia/config/jornadas", AltaJornada("X"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync("/asistencia/config/jornadas/1", new { Nombre = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync($"/asistencia/config/personas/{persona}/jornada", new { JornadaId = 1, VigenciaDesde = "2026-01-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync($"/asistencia/config/personas/{persona}/jornada/terminar", new { Hasta = "2026-02-01" })).StatusCode);
    }
}
