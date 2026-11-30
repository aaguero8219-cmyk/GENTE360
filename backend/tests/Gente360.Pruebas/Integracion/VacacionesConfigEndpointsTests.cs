using System.Net;
using System.Net.Http.Json;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;
using Gente360.Dominio.Expediente;

namespace Gente360.Pruebas.Integracion;

public class VacacionesConfigEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record Tramo(int DesdeMeses, decimal DiasHabilesPorAnio);
    private record ProgAlta(string? Nombre, bool? Activo, Tramo[] Tramos);
    private record ProgDto(long Id, string Nombre, bool Activo, Tramo[] Tramos);
    private record FerAlta(DateOnly? Fecha, string? Nombre, bool? Activo);
    private record FerDto(long Id, DateOnly Fecha, string Nombre, bool Activo);
    private record AprAlta(long PersonaId);
    private record AprDto(long Id, long UnidadId, long PersonaId, string PersonaNombre);
    private record AsigAlta(long? ProgramaId);
    private record AsigDto(long? ProgramaId);

    private async Task<(DatosTenant D, long Inst, HttpClient C)> Entorno(string codigo, bool permiso = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = permiso
            ? await d.Usuario(inst, "c@" + codigo + ".test", permisos: ("vacaciones", "configurar"))
            : await d.Usuario(inst, "c@" + codigo + ".test");
        return (d, inst, d.Cliente(u, inst));
    }

    private async Task<long> NuevaPersona(DatosTenant d, long inst, string num)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = num,
            Nombre = "Ana", PrimerApellido = "Mora", FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<long> NuevaUnidad(DatosTenant d, long inst, string cod)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = cod, Nombre = "U" + cod };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> CrearPrograma(HttpClient c, string nombre)
    {
        var r = await c.PostAsJsonAsync("/vacaciones/config/programas", new ProgAlta(nombre, null, [new Tramo(0, 10), new Tramo(12, 15)]));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ProgDto>())!.Id;
    }

    [Fact]
    public async Task Programa_se_crea_lista_y_actualiza_tramos()
    {
        var (_, _, c) = await Entorno("vc-prog");
        var id = await CrearPrograma(c, "Estandar");
        var lista = await c.GetFromJsonAsync<List<ProgDto>>("/vacaciones/config/programas");
        Assert.Contains(lista!, p => p.Id == id && p.Tramos.Length == 2);

        var put = await c.PutAsJsonAsync($"/vacaciones/config/programas/{id}", new ProgAlta("Estandar 2", true, [new Tramo(0, 12)]));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var uno = await c.GetFromJsonAsync<ProgDto>($"/vacaciones/config/programas/{id}");
        Assert.Equal("Estandar 2", uno!.Nombre);
        Assert.Single(uno.Tramos);
        Assert.Equal(12, uno.Tramos[0].DiasHabilesPorAnio);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/vacaciones/config/programas/{id}")).StatusCode);
        Assert.False((await c.GetFromJsonAsync<ProgDto>($"/vacaciones/config/programas/{id}"))!.Activo);
    }

    [Fact]
    public async Task Programa_tramo_duplicado_es_invalido_y_nombre_requerido()
    {
        var (_, _, c) = await Entorno("vc-trdup");
        var r = await c.PostAsJsonAsync("/vacaciones/config/programas", new ProgAlta("X", null, [new Tramo(0, 10), new Tramo(0, 12)]));
        Assert.True(r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict);
        var r2 = await c.PostAsJsonAsync("/vacaciones/config/programas", new ProgAlta("", null, [new Tramo(0, 10)]));
        Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);
    }

    [Fact]
    public async Task Id_inexistente_da_404()
    {
        var (_, _, c) = await Entorno("vc-404");
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync("/vacaciones/config/programas/999999", new ProgAlta("X", null, [new Tramo(0, 1)]))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync("/vacaciones/config/programas/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync("/vacaciones/config/feriados/999999", new FerAlta(new DateOnly(2026, 1, 1), "X", null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync("/vacaciones/config/feriados/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync("/vacaciones/config/aprobadores/999999")).StatusCode);
    }

    [Fact]
    public async Task Feriado_crea_filtra_por_anio_y_duplicado_da_409()
    {
        var (_, _, c) = await Entorno("vc-fer");
        var r = await c.PostAsJsonAsync("/vacaciones/config/feriados", new FerAlta(new DateOnly(2026, 4, 11), "Juan Santamaria", null));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var f = (await r.Content.ReadFromJsonAsync<FerDto>())!;
        await c.PostAsJsonAsync("/vacaciones/config/feriados", new FerAlta(new DateOnly(2027, 1, 1), "Anio nuevo", null));

        var l26 = await c.GetFromJsonAsync<List<FerDto>>("/vacaciones/config/feriados?anio=2026");
        Assert.Contains(l26!, x => x.Id == f.Id);
        Assert.DoesNotContain(l26!, x => x.Fecha.Year == 2027);

        var dup = await c.PostAsJsonAsync("/vacaciones/config/feriados", new FerAlta(new DateOnly(2026, 4, 11), "Otro", null));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        var put = await c.PutAsJsonAsync($"/vacaciones/config/feriados/{f.Id}", new FerAlta(new DateOnly(2026, 4, 11), "Renombrado", null));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/vacaciones/config/feriados/{f.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/vacaciones/config/feriados", new FerAlta(null, "Sin fecha", null))).StatusCode);
    }

    [Fact]
    public async Task Aprobador_se_agrega_lista_y_elimina()
    {
        var (d, inst, c) = await Entorno("vc-apr");
        var unidad = await NuevaUnidad(d, inst, "A1");
        var persona = await NuevaPersona(d, inst, "AP-1");
        var r = await c.PostAsJsonAsync($"/vacaciones/config/unidades/{unidad}/aprobadores", new AprAlta(persona));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<AprDto>())!;
        var lista = await c.GetFromJsonAsync<List<AprDto>>($"/vacaciones/config/unidades/{unidad}/aprobadores");
        Assert.Contains(lista!, a => a.Id == dto.Id && a.PersonaId == persona && a.PersonaNombre.Contains("Ana"));
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/vacaciones/config/aprobadores/{dto.Id}")).StatusCode);
        Assert.Empty((await c.GetFromJsonAsync<List<AprDto>>($"/vacaciones/config/unidades/{unidad}/aprobadores"))!);
    }

    [Fact]
    public async Task Asignar_programa_a_persona_y_limpiar()
    {
        var (d, inst, c) = await Entorno("vc-asig");
        var persona = await NuevaPersona(d, inst, "AS-1");
        var prog = await CrearPrograma(c, "P");
        var put = await c.PutAsJsonAsync($"/vacaciones/config/personas/{persona}/programa", new AsigAlta(prog));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(prog, (await c.GetFromJsonAsync<AsigDto>($"/vacaciones/config/personas/{persona}/programa"))!.ProgramaId);

        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/vacaciones/config/personas/{persona}/programa", new AsigAlta(null))).StatusCode);
        Assert.Null((await c.GetFromJsonAsync<AsigDto>($"/vacaciones/config/personas/{persona}/programa"))!.ProgramaId);
    }

    [Fact]
    public async Task Asignar_programa_de_otra_institucion_da_400()
    {
        var (d, inst, c) = await Entorno("vc-asig-a");
        var (_, _, cb) = await Entorno("vc-asig-b");
        var progB = await CrearPrograma(cb, "PB");
        var persona = await NuevaPersona(d, inst, "AS-2");
        var r = await c.PutAsJsonAsync($"/vacaciones/config/personas/{persona}/programa", new AsigAlta(progB));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"/vacaciones/config/personas/{persona}/programa", new AsigAlta(999999))).StatusCode);
    }

    [Fact]
    public async Task Sin_permiso_las_escrituras_dan_403()
    {
        var (_, _, c) = await Entorno("vc-403", permiso: false);
        var r = await c.PostAsJsonAsync("/vacaciones/config/programas", new ProgAlta("X", null, [new Tramo(0, 1)]));
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/vacaciones/config/programas")).StatusCode);
    }
}
