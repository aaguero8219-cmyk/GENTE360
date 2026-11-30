using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente.Incapacidades;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// No-fuga a nivel de endpoint: un actor de la institucion A (con incapacidades.configurar, incapacidades.registrar y
/// alcance total de personas) no puede ver ni tocar tipos ni incapacidades de la institucion B. Los ids de B son reales
/// (sembrados en B): la prueba ejerce el cruce de instituciones, no ids inexistentes.
/// </summary>
public class IncapacidadesNoFugaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Ini = new(2027, 3, 1);
    private static readonly DateOnly Fin = new(2027, 3, 10);

    private sealed record TipoDto(long Id);
    private sealed record IncDto(long Id);
    private sealed record Alta(long? TipoIncapacidadId, string? Boleta, DateOnly? FechaInicio, DateOnly? FechaFin, string? Diagnostico,
        long? IncapacidadOrigenId, string? Observacion);

    private sealed record Mundo(DatosTenant D, long InstA, long InstB, HttpClient CA, long PersonaA, long TipoA, long IncA,
        long PersonaB, long TipoB, long IncB, HttpClient CPropioA);

    private static Alta Nueva(long tipo, string boleta) => new(tipo, boleta, Ini, Fin, null, null, null);

    private static async Task<long> Tipo(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var t = new TipoIncapacidad
        {
            InstitucionId = inst, Nombre = "T" + codigo, Codigo = codigo, Emisora = EmisoraIncapacidad.CCSS,
            CuentaAntiguedad = true, Activo = true,
        };
        db.TiposIncapacidad.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static async Task<long> Incapacidad(DatosTenant d, long inst, long persona, long tipo, string boleta)
    {
        await using var db = d.Admin();
        var i = new Incapacidad
        {
            InstitucionId = inst, PersonaId = persona, TipoIncapacidadId = tipo, Boleta = boleta, FechaInicio = Ini, FechaFin = Fin,
            Dias = 10, Estado = EstadoIncapacidad.Registrada, CreadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Incapacidades.Add(i);
        await db.SaveChangesAsync();
        return i.Id;
    }

    private async Task<Mundo> Armar(string sufijo)
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("inf-a-" + sufijo);
        var b = await d.Institucion("inf-b-" + sufijo);

        var pB = await VacSiembra.Persona(d, b, "inf-b-" + sufijo, null, conPrograma: false);
        var tB = await Tipo(d, b, "TB");
        var iB = await Incapacidad(d, b, pB, tB, "BOL-B");

        var pA = await VacSiembra.Persona(d, a, "inf-a-" + sufijo, null, conPrograma: false);
        var tA = await Tipo(d, a, "TA");
        var iA = await Incapacidad(d, a, pA, tA, "BOL-A");
        var actor = await d.UsuarioPoblacion(a, "actor@inf-a-" + sufijo + ".test", null,
            ("incapacidades", "configurar"), ("incapacidades", "registrar"), ("personas", "ver.todas"));
        var propio = d.Cliente(await d.UsuarioPoblacion(a, "propio@inf-a-" + sufijo + ".test", pA), a);
        return new Mundo(d, a, b, d.Cliente(actor, a), pA, tA, iA, pB, tB, iB, propio);
    }

    private async Task AssertBIntacto(Mundo m)
    {
        await using var db = m.D.Admin();
        var i = await db.Incapacidades.SingleAsync(x => x.Id == m.IncB);
        Assert.Equal(EstadoIncapacidad.Registrada, i.Estado);
        Assert.Null(i.AnuladaPor);
        Assert.Null(i.FechaAnulacion);
        Assert.Null(i.MotivoAnulacion);
        Assert.Equal(m.InstB, i.InstitucionId);
        Assert.Equal("BOL-B", i.Boleta);
        var t = await db.TiposIncapacidad.SingleAsync(x => x.Id == m.TipoB);
        Assert.Equal("TTB", t.Nombre);
        Assert.Equal("TB", t.Codigo);
        Assert.True(t.Activo);
        Assert.True(t.CuentaAntiguedad);
        Assert.Equal(m.InstB, t.InstitucionId);
        Assert.Equal(1, await db.Incapacidades.CountAsync(x => x.InstitucionId == m.InstB));
    }

    [Fact]
    public async Task Los_ids_de_B_son_reales_y_el_actor_si_ve_lo_suyo()
    {
        var m = await Armar("real");
        await using var db = m.D.Admin();
        Assert.True(await db.Incapacidades.AnyAsync(x => x.Id == m.IncB && x.InstitucionId == m.InstB));
        Assert.True(await db.TiposIncapacidad.AnyAsync(x => x.Id == m.TipoB && x.InstitucionId == m.InstB));
        // Controles positivos: el mismo actor SI ve y opera lo suyo.
        Assert.Contains(m.TipoA, (await m.CA.GetFromJsonAsync<List<TipoDto>>("/incapacidades/config/tipos"))!.Select(t => t.Id));
        Assert.Contains(m.IncA, (await m.CA.GetFromJsonAsync<List<IncDto>>($"/personas/{m.PersonaA}/incapacidades"))!.Select(i => i.Id));
        Assert.Equal(HttpStatusCode.Created, (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaA}/incapacidades", Nueva(m.TipoA, "BOL-A2"))).StatusCode);
    }

    [Fact]
    public async Task Config_de_tipos_no_lista_ni_modifica_los_de_B()
    {
        var m = await Armar("cfg");
        var lista = (await m.CA.GetFromJsonAsync<List<TipoDto>>("/incapacidades/config/tipos"))!;
        Assert.DoesNotContain(m.TipoB, lista.Select(t => t.Id));
        Assert.Contains(m.TipoA, lista.Select(t => t.Id));

        var put = await m.CA.PutAsJsonAsync($"/incapacidades/config/tipos/{m.TipoB}",
            new { nombre = "Hackeado", codigo = "HK", emisora = "CCSS", cuentaAntiguedad = false, activo = false });
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);

        // Un alta en A con el mismo codigo que el de B no choca con B (unicidad por institucion) y no toca a B.
        var post = await m.CA.PostAsJsonAsync("/incapacidades/config/tipos",
            new { nombre = "Otro", codigo = "TB", emisora = "CCSS", cuentaAntiguedad = true, activo = true });
        Assert.Equal(HttpStatusCode.Created, post.StatusCode);

        await AssertBIntacto(m);
    }

    [Fact]
    public async Task Endpoints_de_registro_sobre_la_persona_de_B_dan_404_y_no_crean_ni_anulan_nada()
    {
        var m = await Armar("reg");
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.GetAsync($"/personas/{m.PersonaB}/incapacidades")).StatusCode);
        // Alta con persona de B y tipo de B / de A.
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaB}/incapacidades", Nueva(m.TipoB, "X-1"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaB}/incapacidades", Nueva(m.TipoA, "X-2"))).StatusCode);
        // Anular la incapacidad de B por la ruta de la persona de B y por la de una persona de A.
        Assert.Equal(HttpStatusCode.NotFound,
            (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaB}/incapacidades/{m.IncB}/anular", new { motivo = "Cruzado" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaA}/incapacidades/{m.IncB}/anular", new { motivo = "Cruzado" })).StatusCode);
        // Alta para persona de A usando el tipo de B: rechazada sin revelar nada de B.
        Assert.Equal(HttpStatusCode.BadRequest, (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaA}/incapacidades", Nueva(m.TipoB, "X-3"))).StatusCode);
        // Alta para persona de A con origen en una incapacidad de B: rechazada.
        var conOrigen = new Alta(m.TipoA, "X-4", Ini, Fin, null, m.IncB, null);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaA}/incapacidades", conOrigen)).StatusCode);

        await AssertBIntacto(m);
        await using var db = m.D.Admin();
        Assert.False(await db.Incapacidades.AnyAsync(x => x.InstitucionId == m.InstA && x.Boleta.StartsWith("X-")));
        Assert.False(await db.Incapacidades.AnyAsync(x => x.PersonaId == m.PersonaB && x.Id != m.IncB));
        // Control positivo: sobre lo suyo el mismo actor si anula (200), por lo que el 404 anterior es aislamiento.
        Assert.Equal(HttpStatusCode.OK,
            (await m.CA.PostAsJsonAsync($"/personas/{m.PersonaA}/incapacidades/{m.IncA}/anular", new { motivo = "Propia" })).StatusCode);
    }

    [Fact]
    public async Task Autoservicio_de_A_no_contiene_datos_de_B()
    {
        var m = await Armar("me");
        var propias = (await m.CPropioA.GetFromJsonAsync<List<IncDto>>("/me/incapacidades"))!;
        Assert.DoesNotContain(m.IncB, propias.Select(i => i.Id));
        Assert.Contains(m.IncA, propias.Select(i => i.Id));
        Assert.DoesNotContain("BOL-B", await m.CPropioA.GetStringAsync("/me/incapacidades"));
        // Solo lectura: no hay escritura bajo /me.
        Assert.NotEqual(HttpStatusCode.Created, (await m.CPropioA.PostAsJsonAsync("/me/incapacidades", Nueva(m.TipoB, "X-5"))).StatusCode);
        await AssertBIntacto(m);
    }
}
