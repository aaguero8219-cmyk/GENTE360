using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Jefatura de unidad efectivo-fechada (Inc 21): historia, no-solape (EXCLUDE) y cache de la jefatura vigente.</summary>
public class JefaturaUnidadTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2026, 6, 15);
    private sealed class RelojFijo : IReloj { public DateOnly HoyCR() => Hoy; }

    private static async Task<long> SembrarUnidad(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var u = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string n)
    {
        await using var db = d.Admin();
        var p = new Gente360.Dominio.Expediente.Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "jf-" + n,
            Nombre = "N" + n, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long?> Cache(DatosTenant d, long unidadId)
    {
        await using var db = d.Admin();
        return (await db.Unidades.AsNoTracking().SingleAsync(u => u.Id == unidadId)).JefaturaPersonaId;
    }

    [Fact]
    public async Task Asignar_deja_el_cache_de_la_unidad_cuando_cubre_hoy()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("jef-cache");
        var u = await SembrarUnidad(d, inst, "U1");
        var p = await SembrarPersona(d, inst, "c1");
        await using var db = d.Admin();
        var repo = new JefaturaUnidadRepositorio(db, new RelojFijo());

        var r = await repo.AsignarAsync(inst, 1, u, p, new DateOnly(2026, 1, 1), null, "obs", default);

        Assert.Equal(ResultadoJefatura.Asignada, r);
        Assert.Equal(p, await Cache(d, u));
        Assert.Single(await repo.HistoriaAsync(inst, u, default));
    }

    [Fact]
    public async Task Rango_solapado_en_la_misma_unidad_es_Solapada()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("jef-solape");
        var u = await SembrarUnidad(d, inst, "U1");
        var p1 = await SembrarPersona(d, inst, "s1");
        var p2 = await SembrarPersona(d, inst, "s2");
        await using var db = d.Admin();
        var repo = new JefaturaUnidadRepositorio(db, new RelojFijo());
        Assert.Equal(ResultadoJefatura.Asignada, await repo.AsignarAsync(inst, 1, u, p1, new DateOnly(2026, 1, 1), new DateOnly(2026, 9, 1), null, default));

        var r = await repo.AsignarAsync(inst, 1, u, p2, new DateOnly(2026, 5, 1), null, null, default);

        Assert.Equal(ResultadoJefatura.Solapada, r);
        Assert.Equal(p1, await Cache(d, u));
        Assert.Single(await repo.HistoriaAsync(inst, u, default));
    }

    [Fact]
    public async Task El_EXCLUDE_rechaza_el_solape_con_INSERT_directo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("jef-excl");
        var u = await SembrarUnidad(d, inst, "U1");
        var p = await SembrarPersona(d, inst, "e1");
        await using var db = d.Admin();
        await db.Database.ExecuteSqlAsync($@"INSERT INTO jefatura_unidad (institucion_id, unidad_id, persona_id, vigencia_desde, vigencia_hasta, fecha_creacion)
            VALUES ({inst}, {u}, {p}, {new DateOnly(2026, 1, 1)}, {new DateOnly(2026, 6, 1)}, now())");
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync($@"INSERT INTO jefatura_unidad (institucion_id, unidad_id, persona_id, vigencia_desde, vigencia_hasta, fecha_creacion)
            VALUES ({inst}, {u}, {p}, {new DateOnly(2026, 3, 1)}, {new DateOnly(2026, 9, 1)}, now())"));
        Assert.Contains("ex_jefatura_unidad_sin_solape", ex.ToString());
        Assert.Contains("23P01", ex.ToString());
    }

    [Fact]
    public async Task Vigente_devuelve_la_de_la_fecha_y_null_fuera_de_rango()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("jef-vig");
        var u = await SembrarUnidad(d, inst, "U1");
        var p1 = await SembrarPersona(d, inst, "v1");
        var p2 = await SembrarPersona(d, inst, "v2");
        await using var db = d.Admin();
        var repo = new JefaturaUnidadRepositorio(db, new RelojFijo());
        await repo.AsignarAsync(inst, 1, u, p1, new DateOnly(2026, 1, 1), new DateOnly(2026, 4, 1), null, default);
        await repo.AsignarAsync(inst, 1, u, p2, new DateOnly(2026, 4, 1), null, null, default);

        Assert.Equal(p1, (await repo.VigenteAsync(inst, u, new DateOnly(2026, 3, 31), default))!.PersonaId);
        Assert.Equal(p2, (await repo.VigenteAsync(inst, u, new DateOnly(2026, 4, 1), default))!.PersonaId); // hasta exclusivo
        Assert.Null(await repo.VigenteAsync(inst, u, new DateOnly(2025, 12, 31), default));
    }

    [Fact]
    public async Task Nueva_jefatura_cerrando_la_anterior_deja_historia_de_dos_y_cache_en_la_nueva()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("jef-hist");
        var u = await SembrarUnidad(d, inst, "U1");
        var p1 = await SembrarPersona(d, inst, "h1");
        var p2 = await SembrarPersona(d, inst, "h2");
        await using var db = d.Admin();
        var repo = new JefaturaUnidadRepositorio(db, new RelojFijo());
        await repo.AsignarAsync(inst, 1, u, p1, new DateOnly(2026, 1, 1), null, null, default);
        var primera = (await repo.HistoriaAsync(inst, u, default)).Single();

        Assert.Equal(ResultadoCierreJefatura.Cerrada, await repo.CerrarAsync(inst, 1, primera.Id, new DateOnly(2026, 6, 1), default));
        Assert.Null(await Cache(d, u)); // cerrada antes de hoy: no hay vigente
        Assert.Equal(ResultadoJefatura.Asignada, await repo.AsignarAsync(inst, 1, u, p2, new DateOnly(2026, 6, 1), null, null, default));

        var historia = await repo.HistoriaAsync(inst, u, default);
        Assert.Equal(2, historia.Count);
        Assert.Equal(new DateOnly(2026, 6, 1), historia[0].VigenciaHasta);
        Assert.Equal(p2, await Cache(d, u));
    }

    [Fact]
    public async Task Validaciones_rango_unidad_y_persona()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("jef-val");
        var otra = await d.Institucion("jef-val-otra");
        var u = await SembrarUnidad(d, inst, "U1");
        var p = await SembrarPersona(d, inst, "x1");
        var pAjena = await SembrarPersona(d, otra, "x2");
        await using var db = d.Admin();
        var repo = new JefaturaUnidadRepositorio(db, new RelojFijo());

        Assert.Equal(ResultadoJefatura.RangoInvalido, await repo.AsignarAsync(inst, 1, u, p, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 1), null, default));
        Assert.Equal(ResultadoJefatura.UnidadInvalida, await repo.AsignarAsync(inst, 1, 999999, p, new DateOnly(2026, 1, 1), null, null, default));
        Assert.Equal(ResultadoJefatura.PersonaInvalida, await repo.AsignarAsync(inst, 1, u, pAjena, new DateOnly(2026, 1, 1), null, null, default));
    }

    [Fact]
    public async Task No_hay_fuga_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("jef-fuga-a");
        var b = await d.Institucion("jef-fuga-b");
        var ua = await SembrarUnidad(d, a, "U1");
        var pa = await SembrarPersona(d, a, "f1");
        await using var db = d.Admin();
        var repo = new JefaturaUnidadRepositorio(db, new RelojFijo());
        await repo.AsignarAsync(a, 1, ua, pa, new DateOnly(2026, 1, 1), null, null, default);

        Assert.Empty(await repo.HistoriaAsync(b, ua, default));
        Assert.Null(await repo.VigenteAsync(b, ua, Hoy, default));
        var jid = (await repo.HistoriaAsync(a, ua, default)).Single().Id;
        Assert.Equal(ResultadoCierreJefatura.NoExiste, await repo.CerrarAsync(b, 1, jid, new DateOnly(2026, 8, 1), default));
    }

    private record JefDto(long Id, long UnidadId, long PersonaId, DateOnly VigenciaDesde, DateOnly? VigenciaHasta, string? Observacion);
    private record Alta(long PersonaId, DateOnly Desde, DateOnly? Hasta, string? Observacion);

    [Fact]
    public async Task Endpoints_alta_solape_409_historia_cierre_y_403()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("jef-http");
        var u = await SembrarUnidad(d, inst, "U1");
        var p1 = await SembrarPersona(d, inst, "w1");
        var p2 = await SembrarPersona(d, inst, "w2");
        var g = d.Cliente(await d.Usuario(inst, "g@jef-http.test", permisos: ("organigrama", "gestionar")), inst);
        var s = d.Cliente(await d.Usuario(inst, "s@jef-http.test", permisos: ("personas", "ver")), inst);

        Assert.Equal(HttpStatusCode.Forbidden, (await s.PostAsJsonAsync($"/organigrama/unidades/{u}/jefaturas", new Alta(p1, new DateOnly(2026, 1, 1), null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await g.PostAsJsonAsync($"/organigrama/unidades/{u}/jefaturas", new Alta(p1, new DateOnly(2026, 1, 1), null, "x"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await g.PostAsJsonAsync($"/organigrama/unidades/{u}/jefaturas", new Alta(p2, new DateOnly(2026, 2, 1), null, null))).StatusCode);
        var lista = await s.GetFromJsonAsync<List<JefDto>>($"/organigrama/unidades/{u}/jefaturas");
        var j = Assert.Single(lista!);
        Assert.Equal(HttpStatusCode.NoContent, (await g.DeleteAsync($"/organigrama/jefaturas/{j.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await g.DeleteAsync("/organigrama/jefaturas/999999")).StatusCode);
    }

    private async Task<(HttpClient C, long U, long P1, long P2)> Http(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = await SembrarUnidad(d, inst, "U1");
        var p1 = await SembrarPersona(d, inst, "q1");
        var p2 = await SembrarPersona(d, inst, "q2");
        var c = d.Cliente(await d.Usuario(inst, $"g@{codigo}.test", permisos: ("organigrama", "gestionar")), inst);
        return (c, u, p1, p2);
    }

    [Fact]
    public async Task Observacion_demasiado_larga_es_400_y_no_se_inserta()
    {
        var (c, u, p1, _) = await Http("jef-largo");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/organigrama/unidades/{u}/jefaturas", new Alta(p1, new DateOnly(2026, 1, 1), null, new string('x', 501)))).StatusCode);
        Assert.Empty((await c.GetFromJsonAsync<List<JefDto>>($"/organigrama/unidades/{u}/jefaturas"))!);
    }

    [Fact]
    public async Task Delete_de_jefatura_de_otra_institucion_es_404()
    {
        var (a, ua, pa, _) = await Http("jef-del-a");
        var (b, _, _, _) = await Http("jef-del-b");
        await a.PostAsJsonAsync($"/organigrama/unidades/{ua}/jefaturas", new Alta(pa, new DateOnly(2020, 1, 1), null, null));
        var id = (await a.GetFromJsonAsync<List<JefDto>>($"/organigrama/unidades/{ua}/jefaturas"))!.Single().Id;
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/organigrama/jefaturas/{id}")).StatusCode);
        Assert.Null((await a.GetFromJsonAsync<List<JefDto>>($"/organigrama/unidades/{ua}/jefaturas"))!.Single().VigenciaHasta);
    }

    [Fact]
    public async Task Delete_de_jefatura_futura_la_anula_y_desaparece()
    {
        var (c, u, p, _) = await Http("jef-anula");
        await c.PostAsJsonAsync($"/organigrama/unidades/{u}/jefaturas", new Alta(p, new DateOnly(2099, 1, 1), null, null));
        var id = (await c.GetFromJsonAsync<List<JefDto>>($"/organigrama/unidades/{u}/jefaturas"))!.Single().Id;
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/organigrama/jefaturas/{id}")).StatusCode);
        Assert.Empty((await c.GetFromJsonAsync<List<JefDto>>($"/organigrama/unidades/{u}/jefaturas"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync($"/organigrama/jefaturas/{id}")).StatusCode);
    }

    [Fact]
    public async Task Cerrar_con_rango_invalido_una_jefatura_ya_vigente_es_400()
    {
        var (c, u, p, _) = await Http("jef-rango");
        await c.PostAsJsonAsync($"/organigrama/unidades/{u}/jefaturas", new Alta(p, new DateOnly(2020, 1, 1), null, null));
        var id = (await c.GetFromJsonAsync<List<JefDto>>($"/organigrama/unidades/{u}/jefaturas"))!.Single().Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await c.DeleteAsync($"/organigrama/jefaturas/{id}?hasta=2019-01-01")).StatusCode);
        Assert.Null((await c.GetFromJsonAsync<List<JefDto>>($"/organigrama/unidades/{u}/jefaturas"))!.Single().VigenciaHasta);
    }

    [Fact]
    public async Task Extender_un_cierre_hasta_chocar_con_la_siguiente_es_409()
    {
        var (c, u, p1, p2) = await Http("jef-extiende");
        await c.PostAsJsonAsync($"/organigrama/unidades/{u}/jefaturas", new Alta(p1, new DateOnly(2020, 1, 1), new DateOnly(2021, 1, 1), null));
        await c.PostAsJsonAsync($"/organigrama/unidades/{u}/jefaturas", new Alta(p2, new DateOnly(2021, 1, 1), null, null));
        var primera = (await c.GetFromJsonAsync<List<JefDto>>($"/organigrama/unidades/{u}/jefaturas"))!.First().Id;
        Assert.Equal(HttpStatusCode.Conflict, (await c.DeleteAsync($"/organigrama/jefaturas/{primera}?hasta=2022-01-01")).StatusCode);
    }
}
