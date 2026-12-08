using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;

namespace Gente360.Pruebas.Integracion;

public class HorasExtraConfigTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const string RutaParam = "/horas-extra/config/parametros";
    private const string RutaCadenas = "/horas-extra/config/cadenas";

    private record PasoDto(int Orden, long AprobadorPersonaId);
    private record CadenaDto(long Id, string Nombre, string Codigo, bool Activo, List<PasoDto> Pasos);
    private record CadenaAlta(string? Nombre, string? Codigo, bool? Activo);
    private record ParamDto(int DivisorHoras, decimal FactorOrdinaria, decimal FactorFeriadoDescanso, int TopeHorasDia, long? TipoAprobacionId);

    private async Task<(HttpClient C, long Inst, DatosTenant D)> Entorno(string codigo, bool permiso = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var u = permiso
            ? await d.Usuario(inst, "c@" + codigo + ".test", permisos: ("horas-extra", "configurar"))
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

    private static async Task<long> CrearCadena(HttpClient c, string nombre = "Cadena HE", string codigo = "HE1")
    {
        var r = await c.PostAsJsonAsync(RutaCadenas, new CadenaAlta(nombre, codigo, null));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<CadenaDto>())!.Id;
    }

    [Fact]
    public async Task Parametros_sin_fila_devuelven_defaults()
    {
        var (c, _, _) = await Entorno("he-def");
        var p = (await c.GetFromJsonAsync<ParamDto>(RutaParam))!;
        Assert.Equal(240, p.DivisorHoras);
        Assert.Equal(1.5m, p.FactorOrdinaria);
        Assert.Equal(2.0m, p.FactorFeriadoDescanso);
        Assert.Equal(12, p.TopeHorasDia);
        Assert.Null(p.TipoAprobacionId);
    }

    [Fact]
    public async Task Put_parametros_persiste_actualiza_y_el_get_lo_refleja()
    {
        var (c, _, _) = await Entorno("he-par");
        var id = await CrearCadena(c);
        var r = await c.PutAsJsonAsync(RutaParam, new ParamDto(208, 1.25m, 2.5m, 10, id));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var p = (await c.GetFromJsonAsync<ParamDto>(RutaParam))!;
        Assert.Equal(new ParamDto(208, 1.25m, 2.5m, 10, id), p);

        // segundo PUT actualiza la misma fila (una por institucion)
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync(RutaParam, new ParamDto(240, 1.5m, 2.0m, 12, null))).StatusCode);
        Assert.Equal(new ParamDto(240, 1.5m, 2.0m, 12, null), (await c.GetFromJsonAsync<ParamDto>(RutaParam))!);
    }

    [Fact]
    public async Task Put_parametros_invalidos_dan_400()
    {
        var (c, _, _) = await Entorno("he-par-inv");
        var (cb, _, _) = await Entorno("he-par-inv-b");
        var ajena = await CrearCadena(cb);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(RutaParam, new ParamDto(0, 1.5m, 2m, 12, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(RutaParam, new ParamDto(240, 0m, 2m, 12, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(RutaParam, new ParamDto(240, 1.5m, 2m, 0, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(RutaParam, new ParamDto(240, 1.5m, 2m, 25, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(RutaParam, new ParamDto(240, 1.5m, 2m, 12, 999999))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync(RutaParam, new ParamDto(240, 1.5m, 2m, 12, ajena))).StatusCode);
    }

    [Fact]
    public async Task Cadena_crea_actualiza_lista_y_pasos_vuelven_ordenados()
    {
        var (c, inst, d) = await Entorno("he-cad");
        var p1 = await Persona(d, inst, "h1");
        var p2 = await Persona(d, inst, "h2");
        var p3 = await Persona(d, inst, "h3");
        var id = await CrearCadena(c);

        var r = await c.PutAsJsonAsync($"{RutaCadenas}/{id}/pasos",
            new[] { new PasoDto(2, p3), new PasoDto(1, p1), new PasoDto(2, p2) });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var t = (await c.GetFromJsonAsync<List<CadenaDto>>(RutaCadenas))!.Single(x => x.Id == id);
        Assert.Equal([1, 2, 2], t.Pasos.Select(p => p.Orden));
        Assert.Equal(p1, t.Pasos[0].AprobadorPersonaId);

        var put = await c.PutAsJsonAsync($"{RutaCadenas}/{id}", new CadenaAlta("Renombrada", "HE1", false));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var t2 = (await c.GetFromJsonAsync<List<CadenaDto>>(RutaCadenas))!.Single(x => x.Id == id);
        Assert.Equal("Renombrada", t2.Nombre);
        Assert.False(t2.Activo);
        Assert.Equal(3, t2.Pasos.Count);

        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"{RutaCadenas}/{id}/pasos", Array.Empty<PasoDto>())).StatusCode);
        Assert.Empty((await c.GetFromJsonAsync<List<CadenaDto>>(RutaCadenas))!.Single(x => x.Id == id).Pasos);
    }

    [Fact]
    public async Task Cadena_valida_nombre_codigo_duplicado_y_pasos()
    {
        var (c, inst, d) = await Entorno("he-val");
        var (_, instB, dB) = await Entorno("he-val-b");
        var p1 = await Persona(d, inst, "v1");
        var ajena = await Persona(dB, instB, "v2");
        var id = await CrearCadena(c, "Uno", "UNO");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(RutaCadenas, new CadenaAlta(" ", "X", null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(RutaCadenas, new CadenaAlta("X", "", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(RutaCadenas, new CadenaAlta("Otra", "uno", null))).StatusCode);
        var otra = await CrearCadena(c, "Dos", "DOS");
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"{RutaCadenas}/{otra}", new CadenaAlta("Dos", "UNO", null))).StatusCode);

        await c.PutAsJsonAsync($"{RutaCadenas}/{id}/pasos", new[] { new PasoDto(1, p1) });
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"{RutaCadenas}/{id}/pasos", new[] { new PasoDto(1, ajena) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"{RutaCadenas}/{id}/pasos", new[] { new PasoDto(0, p1) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"{RutaCadenas}/{id}/pasos", new[] { new PasoDto(1, p1), new PasoDto(1, p1) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync($"{RutaCadenas}/999999/pasos", new[] { new PasoDto(1, p1) })).StatusCode);
        Assert.Equal([new PasoDto(1, p1)], (await c.GetFromJsonAsync<List<CadenaDto>>(RutaCadenas))!.Single(x => x.Id == id).Pasos);
    }

    [Fact]
    public async Task Sin_permiso_todos_los_verbos_dan_403()
    {
        var (c, _, _) = await Entorno("he-403", permiso: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(RutaParam)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(RutaParam, new ParamDto(240, 1.5m, 2m, 12, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(RutaCadenas)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync(RutaCadenas, new CadenaAlta("x", "x", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(RutaCadenas + "/1", new CadenaAlta("x", "x", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync(RutaCadenas + "/1/pasos", Array.Empty<PasoDto>())).StatusCode);
    }

    [Fact]
    public async Task Aislamiento_entre_instituciones()
    {
        var (ca, instA, da) = await Entorno("he-xa");
        var (cb, _, _) = await Entorno("he-xb");
        var idA = await CrearCadena(ca, "Solo A", "SA");
        var pA = await Persona(da, instA, "x1");
        await ca.PutAsJsonAsync($"{RutaCadenas}/{idA}/pasos", new[] { new PasoDto(1, pA) });
        await ca.PutAsJsonAsync(RutaParam, new ParamDto(200, 1.5m, 2m, 8, idA));

        Assert.DoesNotContain((await cb.GetFromJsonAsync<List<CadenaDto>>(RutaCadenas))!, x => x.Id == idA);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PutAsJsonAsync($"{RutaCadenas}/{idA}", new CadenaAlta("hack", "SA", null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cb.PutAsJsonAsync($"{RutaCadenas}/{idA}/pasos", Array.Empty<PasoDto>())).StatusCode);
        Assert.Equal(240, (await cb.GetFromJsonAsync<ParamDto>(RutaParam))!.DivisorHoras);
        Assert.Equal(200, (await ca.GetFromJsonAsync<ParamDto>(RutaParam))!.DivisorHoras);
        Assert.Single((await ca.GetFromJsonAsync<List<CadenaDto>>(RutaCadenas))!.Single(x => x.Id == idA).Pasos);
    }
}
