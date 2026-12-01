using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;

namespace Gente360.Pruebas.Integracion;

public class AccionesPersonalConfigTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string RutaAprob = "/acciones-personal/config/tipos-aprobacion";
    private const string RutaAccion = "/acciones-personal/config/tipos-accion";

    private record PasoDto(int Orden, long AprobadorPersonaId);
    private record AprobDto(long Id, string Nombre, bool Activo, List<PasoDto> Pasos);
    private record AprobAlta(string? Nombre, bool? Activo);
    private record AccionAlta(string? Nombre, string? Codigo, string? Clase, long? TipoAprobacionId, bool? Activo);
    private record AccionDto(long Id, string Nombre, string Codigo, string Clase, long TipoAprobacionId, bool Activo);

    private async Task<(HttpClient C, long Inst, DatosTenant D)> Entorno(string codigo, bool permiso = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = permiso
            ? await d.Usuario(inst, "c@" + codigo + ".test", permisos: ("acciones-personal", "configurar"))
            : await d.Usuario(inst, "c@" + codigo + ".test");
        return (d.Cliente(u, inst), inst, d);
    }

    private static async Task<long> Persona(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = numero,
            Nombre = "N" + numero, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> CrearAprob(HttpClient c, string nombre = "Cadena A")
    {
        var r = await c.PostAsJsonAsync(RutaAprob, new AprobAlta(nombre, null));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<AprobDto>())!.Id;
    }

    [Fact]
    public async Task Tipo_de_aprobacion_crea_actualiza_y_lista()
    {
        var (c, _, _) = await Entorno("ap-crud");
        var id = await CrearAprob(c, "Estandar");
        var put = await c.PutAsJsonAsync($"{RutaAprob}/{id}", new AprobAlta("Estandar 2", false));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var lista = (await c.GetFromJsonAsync<List<AprobDto>>(RutaAprob))!;
        var t = Assert.Single(lista, x => x.Id == id);
        Assert.Equal("Estandar 2", t.Nombre);
        Assert.False(t.Activo);
        Assert.Empty(t.Pasos);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(RutaAprob, new AprobAlta("  ", null))).StatusCode);
    }

    [Fact]
    public async Task Pasos_ordenados_con_varias_personas_por_orden_se_guardan_y_se_reemplazan()
    {
        var (c, inst, d) = await Entorno("ap-pasos");
        var p1 = await Persona(d, inst, "p1");
        var p2 = await Persona(d, inst, "p2");
        var p3 = await Persona(d, inst, "p3");
        var id = await CrearAprob(c);

        // se envian desordenados; deben leerse ordenados; el orden 2 tiene dos personas
        var r = await c.PutAsJsonAsync($"{RutaAprob}/{id}/pasos",
            new[] { new PasoDto(2, p3), new PasoDto(1, p1), new PasoDto(2, p2) });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var t = (await c.GetFromJsonAsync<List<AprobDto>>(RutaAprob))!.Single(x => x.Id == id);
        Assert.Equal([1, 2, 2], t.Pasos.Select(p => p.Orden));
        Assert.Equal(p1, t.Pasos[0].AprobadorPersonaId);
        Assert.Equal(new[] { p2, p3 }.OrderBy(x => x), t.Pasos.Skip(1).Select(p => p.AprobadorPersonaId).OrderBy(x => x));

        // reemplazo completo
        var r2 = await c.PutAsJsonAsync($"{RutaAprob}/{id}/pasos", new[] { new PasoDto(1, p2) });
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        var t2 = (await c.GetFromJsonAsync<List<AprobDto>>(RutaAprob))!.Single(x => x.Id == id);
        Assert.Equal([new PasoDto(1, p2)], t2.Pasos);

        // vaciar la cadena
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"{RutaAprob}/{id}/pasos", Array.Empty<PasoDto>())).StatusCode);
        Assert.Empty((await c.GetFromJsonAsync<List<AprobDto>>(RutaAprob))!.Single(x => x.Id == id).Pasos);
    }

    [Fact]
    public async Task Pasos_invalidos_dan_400_y_no_alteran_la_cadena()
    {
        var (c, inst, d) = await Entorno("ap-pasos-inv");
        var (_, instB, dB) = await Entorno("ap-pasos-inv-b");
        var p1 = await Persona(d, inst, "q1");
        var ajena = await Persona(dB, instB, "q2");
        var id = await CrearAprob(c);
        await c.PutAsJsonAsync($"{RutaAprob}/{id}/pasos", new[] { new PasoDto(1, p1) });

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"{RutaAprob}/{id}/pasos", new[] { new PasoDto(1, ajena) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"{RutaAprob}/{id}/pasos", new[] { new PasoDto(1, 999999) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"{RutaAprob}/{id}/pasos", new[] { new PasoDto(0, p1) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"{RutaAprob}/{id}/pasos", new[] { new PasoDto(1, p1), new PasoDto(1, p1) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync($"{RutaAprob}/999999/pasos", new[] { new PasoDto(1, p1) })).StatusCode);
        var t = (await c.GetFromJsonAsync<List<AprobDto>>(RutaAprob))!.Single(x => x.Id == id);
        Assert.Equal([new PasoDto(1, p1)], t.Pasos);
    }

    [Fact]
    public async Task Tipo_de_accion_crud_con_clase_string_y_filtro_soloActivos()
    {
        var (c, _, _) = await Entorno("ta-crud");
        var ap = await CrearAprob(c);
        var r = await c.PostAsJsonAsync(RutaAccion, new AccionAlta("Traslado", "TRA", "Traslado", ap, null));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var dto = (await r.Content.ReadFromJsonAsync<AccionDto>())!;
        Assert.Equal("Traslado", dto.Clase);
        Assert.True(dto.Activo);
        Assert.Equal(ap, dto.TipoAprobacionId);

        var put = await c.PutAsJsonAsync($"{RutaAccion}/{dto.Id}", new AccionAlta("Cambio de jornada", "CJ", "CambioJornada", ap, false));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var u = (await put.Content.ReadFromJsonAsync<AccionDto>())!;
        Assert.Equal("CambioJornada", u.Clase);
        Assert.False(u.Activo);
        Assert.Contains((await c.GetFromJsonAsync<List<AccionDto>>(RutaAccion))!, x => x.Id == dto.Id);
        Assert.DoesNotContain((await c.GetFromJsonAsync<List<AccionDto>>(RutaAccion + "?soloActivos=true"))!, x => x.Id == dto.Id);
    }

    [Fact]
    public async Task Tipo_de_accion_valida_clase_aprobacion_y_duplicado()
    {
        var (c, _, _) = await Entorno("ta-val");
        var (cb, _, _) = await Entorno("ta-val-b");
        var ap = await CrearAprob(c);
        var apB = await CrearAprob(cb);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(RutaAccion, new AccionAlta("X", "X", "Inexistente", ap, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(RutaAccion, new AccionAlta("X", "X", "1", ap, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(RutaAccion, new AccionAlta("X", "X", "Traslado", 999999, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(RutaAccion, new AccionAlta("X", "X", "Traslado", apB, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(RutaAccion, new AccionAlta("", "X", "Traslado", ap, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(RutaAccion, new AccionAlta("A", "AAA", "Ascenso", ap, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(RutaAccion, new AccionAlta("B", "aaa", "Ascenso", ap, null))).StatusCode);
    }

    [Fact]
    public async Task Sin_permiso_todos_los_verbos_dan_403()
    {
        var (c, _, _) = await Entorno("ap-403", permiso: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(RutaAprob)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync(RutaAprob, new AprobAlta("x", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(RutaAprob + "/1", new AprobAlta("x", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(RutaAprob + "/1/pasos", Array.Empty<PasoDto>())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(RutaAccion)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync(RutaAccion, new AccionAlta("x", "x", "Traslado", 1, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(RutaAccion + "/1", new AccionAlta("x", "x", "Traslado", 1, null))).StatusCode);
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var (ca, instA, da) = await Entorno("ap-xa");
        var (cb, _, _) = await Entorno("ap-xb");
        var apA = await CrearAprob(ca, "Solo A");
        var pA = await Persona(da, instA, "z1");
        await ca.PutAsJsonAsync($"{RutaAprob}/{apA}/pasos", new[] { new PasoDto(1, pA) });
        var taA = (await (await ca.PostAsJsonAsync(RutaAccion, new AccionAlta("Solo A", "SA", "Traslado", apA, null))).Content.ReadFromJsonAsync<AccionDto>())!.Id;

        Assert.DoesNotContain((await cb.GetFromJsonAsync<List<AprobDto>>(RutaAprob))!, x => x.Id == apA);
        Assert.DoesNotContain((await cb.GetFromJsonAsync<List<AccionDto>>(RutaAccion))!, x => x.Id == taA);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PutAsJsonAsync($"{RutaAprob}/{apA}", new AprobAlta("hack", null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PutAsJsonAsync($"{RutaAprob}/{apA}/pasos", Array.Empty<PasoDto>())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PutAsJsonAsync($"{RutaAccion}/{taA}", new AccionAlta("hack", "H", "Traslado", apA, null))).StatusCode);
        var intacto = (await ca.GetFromJsonAsync<List<AprobDto>>(RutaAprob))!.Single(x => x.Id == apA);
        Assert.Equal("Solo A", intacto.Nombre);
        Assert.Single(intacto.Pasos);
    }
}
