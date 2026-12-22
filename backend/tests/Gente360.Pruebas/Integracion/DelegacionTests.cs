using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Organigrama;
using Gente360.Infraestructura.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Delegacion / suplencia manual de aprobaciones (Inc 21): vigencia, validaciones y aislamiento por institucion.</summary>
public class DelegacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> SembrarPersona(DatosTenant d, long inst, string n)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "dg-" + n,
            Nombre = "N" + n, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static DelegacionAprobacion Nueva(long inst, long delegante, long suplente, DateOnly desde, DateOnly? hasta,
        AlcanceDelegacion alcance = AlcanceDelegacion.Todos, string? tramite = null) => new()
    {
        InstitucionId = inst, PersonaDeleganteId = delegante, PersonaSuplenteId = suplente, Alcance = alcance, TipoTramite = tramite,
        VigenciaDesde = desde, VigenciaHasta = hasta, Motivo = MotivoDelegacion.Vacaciones, Origen = OrigenDelegacion.Manual,
    };

    [Fact]
    public async Task Alta_valida_y_vigente_a_fecha_dentro_del_rango()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dlg-alta");
        var a = await SembrarPersona(d, inst, "a1");
        var b = await SembrarPersona(d, inst, "a2");
        await using var db = d.Admin();
        var repo = new DelegacionRepositorio(db);

        Assert.Equal(ResultadoDelegacion.Creada, await repo.CrearAsync(Nueva(inst, a, b, new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1)), 1, default));

        Assert.Single(await repo.VigentesDeDeleganteAsync(inst, a, new DateOnly(2026, 3, 15), default));
        Assert.Single(await repo.VigentesDeDeleganteAsync(inst, a, new DateOnly(2026, 3, 1), default));
        Assert.Empty(await repo.VigentesDeDeleganteAsync(inst, a, new DateOnly(2026, 4, 1), default)); // hasta exclusivo
        Assert.Empty(await repo.VigentesDeDeleganteAsync(inst, a, new DateOnly(2026, 2, 28), default));
    }

    [Fact]
    public async Task Auto_delegacion_y_rango_invalido()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dlg-val");
        var a = await SembrarPersona(d, inst, "v1");
        var b = await SembrarPersona(d, inst, "v2");
        await using var db = d.Admin();
        var repo = new DelegacionRepositorio(db);

        Assert.Equal(ResultadoDelegacion.AutoDelegacion, await repo.CrearAsync(Nueva(inst, a, a, new DateOnly(2026, 3, 1), null), 1, default));
        Assert.Equal(ResultadoDelegacion.RangoInvalido, await repo.CrearAsync(Nueva(inst, a, b, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 1)), 1, default));
        Assert.Equal(ResultadoDelegacion.RangoInvalido, await repo.CrearAsync(Nueva(inst, a, b, new DateOnly(2026, 3, 1), new DateOnly(2026, 2, 1)), 1, default));
        Assert.Empty(await repo.ListarAsync(inst, null, default));
    }

    [Fact]
    public async Task Solape_de_Todos_choca_pero_PorTramite_de_tipos_distintos_no()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dlg-solape");
        var a = await SembrarPersona(d, inst, "s1");
        var b = await SembrarPersona(d, inst, "s2");
        var c = await SembrarPersona(d, inst, "s3");
        await using var db = d.Admin();
        var repo = new DelegacionRepositorio(db);

        Assert.Equal(ResultadoDelegacion.Creada, await repo.CrearAsync(Nueva(inst, a, b, new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1)), 1, default));
        Assert.Equal(ResultadoDelegacion.SolapeTotal, await repo.CrearAsync(Nueva(inst, a, c, new DateOnly(2026, 3, 15), null), 1, default));
        Assert.Equal(ResultadoDelegacion.Creada, await repo.CrearAsync(Nueva(inst, a, c, new DateOnly(2026, 4, 1), null), 1, default)); // contigua

        Assert.Equal(ResultadoDelegacion.Creada, await repo.CrearAsync(Nueva(inst, b, c, new DateOnly(2026, 3, 1), null, AlcanceDelegacion.PorTramite, "VACACIONES"), 1, default));
        Assert.Equal(ResultadoDelegacion.Creada, await repo.CrearAsync(Nueva(inst, b, a, new DateOnly(2026, 3, 1), null, AlcanceDelegacion.PorTramite, "HORAS_EXTRA"), 1, default));
        Assert.Equal(ResultadoDelegacion.SolapeTotal, await repo.CrearAsync(Nueva(inst, b, a, new DateOnly(2026, 5, 1), null, AlcanceDelegacion.PorTramite, "VACACIONES"), 1, default));
    }

    [Fact]
    public async Task Listar_por_persona_como_delegante_o_suplente()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("dlg-lista");
        var a = await SembrarPersona(d, inst, "l1");
        var b = await SembrarPersona(d, inst, "l2");
        var c = await SembrarPersona(d, inst, "l3");
        await using var db = d.Admin();
        var repo = new DelegacionRepositorio(db);
        await repo.CrearAsync(Nueva(inst, a, b, new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1)), 1, default);
        await repo.CrearAsync(Nueva(inst, c, a, new DateOnly(2026, 3, 1), null), 1, default);

        Assert.Equal(2, (await repo.ListarAsync(inst, null, default)).Count);
        Assert.Equal(2, (await repo.ListarAsync(inst, a, default)).Count);
        Assert.Single(await repo.ListarAsync(inst, b, default));
    }

    [Fact]
    public async Task No_hay_fuga_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var i1 = await d.Institucion("dlg-fuga-a");
        var i2 = await d.Institucion("dlg-fuga-b");
        var a = await SembrarPersona(d, i1, "f1");
        var b = await SembrarPersona(d, i1, "f2");
        await using var db = d.Admin();
        var repo = new DelegacionRepositorio(db);
        await repo.CrearAsync(Nueva(i1, a, b, new DateOnly(2026, 3, 1), null), 1, default);
        var id = (await repo.ListarAsync(i1, null, default)).Single().Id;

        Assert.Empty(await repo.ListarAsync(i2, null, default));
        Assert.Empty(await repo.VigentesDeDeleganteAsync(i2, a, new DateOnly(2026, 6, 1), default));
        Assert.False(await repo.EliminarAsync(i2, 1, id, default));
        Assert.True(await repo.EliminarAsync(i1, 1, id, default));
        Assert.Empty(await repo.ListarAsync(i1, null, default));
    }

    private record DelDto(long Id, long PersonaDeleganteId, long PersonaSuplenteId, string Alcance, string? TipoTramite,
        DateOnly VigenciaDesde, DateOnly? VigenciaHasta, string Motivo, string Origen, decimal? LimiteMonto, string? Observacion);
    private record Alta(long Delegante, long Suplente, string Alcance, string? TipoTramite, DateOnly Desde, DateOnly? Hasta,
        string Motivo, decimal? LimiteMonto, string? Observacion);

    private async Task<(HttpClient G, HttpClient S, long P1, long P2)> Http(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var p1 = await SembrarPersona(d, inst, "h1");
        var p2 = await SembrarPersona(d, inst, "h2");
        var g = d.Cliente(await d.Usuario(inst, $"g@{codigo}.test", permisos: ("organigrama", "gestionar")), inst);
        var s = d.Cliente(await d.Usuario(inst, $"s@{codigo}.test", permisos: ("personas", "ver")), inst);
        return (g, s, p1, p2);
    }

    [Fact]
    public async Task Endpoints_201_400_409_lista_delete_y_403()
    {
        var (g, s, p1, p2) = await Http("dlg-http");
        Alta A(long d, long su, DateOnly desde, DateOnly? hasta, string alcance = "Todos", string? tr = null) =>
            new(d, su, alcance, tr, desde, hasta, "Vacaciones", 5000m, "obs");

        Assert.Equal(HttpStatusCode.Forbidden, (await s.PostAsJsonAsync("/organigrama/delegaciones", A(p1, p2, new DateOnly(2026, 3, 1), null))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await g.PostAsJsonAsync("/organigrama/delegaciones", A(p1, p2, new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await g.PostAsJsonAsync("/organigrama/delegaciones", A(p1, p1, new DateOnly(2026, 6, 1), null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await g.PostAsJsonAsync("/organigrama/delegaciones", A(p1, p2, new DateOnly(2026, 6, 1), new DateOnly(2026, 5, 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await g.PostAsJsonAsync("/organigrama/delegaciones", A(p1, p2, new DateOnly(2026, 3, 10), null))).StatusCode);

        var lista = await s.GetFromJsonAsync<List<DelDto>>($"/organigrama/delegaciones?persona={p2}");
        var x = Assert.Single(lista!);
        Assert.Equal("Todos", x.Alcance);
        Assert.Equal("Manual", x.Origen);
        Assert.Equal(5000m, x.LimiteMonto);
        Assert.Empty((await s.GetFromJsonAsync<List<DelDto>>("/organigrama/delegaciones?persona=999999"))!);

        Assert.Equal(HttpStatusCode.Forbidden, (await s.DeleteAsync($"/organigrama/delegaciones/{x.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await g.DeleteAsync($"/organigrama/delegaciones/{x.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await g.DeleteAsync($"/organigrama/delegaciones/{x.Id}")).StatusCode);
    }

    [Fact]
    public async Task Observacion_o_tramite_demasiado_largos_son_400_y_no_se_inserta()
    {
        var (g, _, p1, p2) = await Http("dlg-largo");
        var desde = new DateOnly(2026, 3, 1);
        Assert.Equal(HttpStatusCode.BadRequest, (await g.PostAsJsonAsync("/organigrama/delegaciones",
            new Alta(p1, p2, "Todos", null, desde, null, "Permiso", null, new string('x', 501)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await g.PostAsJsonAsync("/organigrama/delegaciones",
            new Alta(p1, p2, "PorTramite", new string('t', 51), desde, null, "Permiso", null, null))).StatusCode);
        Assert.Empty((await g.GetFromJsonAsync<List<DelDto>>("/organigrama/delegaciones"))!);
        Assert.Equal(HttpStatusCode.Created, (await g.PostAsJsonAsync("/organigrama/delegaciones",
            new Alta(p1, p2, "Todos", null, desde, null, "Permiso", null, new string('x', 500)))).StatusCode);
    }

    [Fact]
    public async Task Endpoints_no_filtran_entre_instituciones()
    {
        var (a, _, pa1, pa2) = await Http("dlg-http-a");
        var (b, _, pb1, pb2) = await Http("dlg-http-b");
        await a.PostAsJsonAsync("/organigrama/delegaciones", new Alta(pa1, pa2, "Todos", null, new DateOnly(2026, 3, 1), null, "Permiso", null, null));
        var id = (await a.GetFromJsonAsync<List<DelDto>>("/organigrama/delegaciones"))!.Single().Id;

        Assert.Empty((await b.GetFromJsonAsync<List<DelDto>>("/organigrama/delegaciones"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await b.DeleteAsync($"/organigrama/delegaciones/{id}")).StatusCode);
        // personas de otra institucion: la FK compuesta lo impide -> 400, nunca se crea
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/organigrama/delegaciones", new Alta(pa1, pb2, "Todos", null, new DateOnly(2026, 3, 1), null, "Permiso", null, null))).StatusCode);
        Assert.Single((await a.GetFromJsonAsync<List<DelDto>>("/organigrama/delegaciones"))!);
    }
}
