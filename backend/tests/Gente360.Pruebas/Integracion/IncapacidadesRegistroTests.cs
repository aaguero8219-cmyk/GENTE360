using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Expediente.Incapacidades;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class IncapacidadesRegistroTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Ini = new(2027, 3, 1);
    private static readonly DateOnly Fin = new(2027, 3, 10);

    private record Alta(long? TipoIncapacidadId, string? Boleta, DateOnly? FechaInicio, DateOnly? FechaFin, string? Diagnostico,
        long? IncapacidadOrigenId, string? Observacion);
    private record Inc(long Id, long PersonaId, long TipoIncapacidadId, string Boleta, DateOnly FechaInicio, DateOnly FechaFin,
        int Dias, string Estado, long? PeriodoNoComputableId, string? MotivoAnulacion);
    private record Anul(string? Motivo);

    private static Alta Nueva(long tipo, string? boleta = "B-1", DateOnly? ini = null, DateOnly? fin = null, long? origen = null) =>
        new(tipo, boleta, ini ?? Ini, fin ?? Fin, null, origen, null);

    private static async Task<long> Tipo(DatosTenant d, long inst, string codigo, bool cuenta, bool activo = true)
    {
        await using var db = d.Admin();
        var t = new TipoIncapacidad
        {
            InstitucionId = inst, Nombre = "T" + codigo, Codigo = codigo, Emisora = EmisoraIncapacidad.CCSS,
            CuentaAntiguedad = cuenta, Activo = activo,
        };
        db.TiposIncapacidad.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient C)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await VacSiembra.Persona(d, inst, codigo, null, conPrograma: false);
        var rh = await d.UsuarioPoblacion(inst, "rh@" + codigo + ".test", null,
            ("incapacidades", "registrar"), ("personas", "ver.todas"));
        return (d, inst, persona, d.Cliente(rh, inst));
    }

    private static async Task<List<PeriodoNoComputable>> Periodos(DatosTenant d, long persona)
    {
        await using var db = d.Admin();
        return await db.PeriodosNoComputables.Where(p => p.PersonaId == persona).ToListAsync();
    }

    [Fact]
    public async Task Tipo_que_no_cuenta_crea_un_periodo_con_el_rango_y_dias_naturales()
    {
        var (d, inst, p, c) = await Entorno("ir-a");
        var t = await Tipo(d, inst, "NC", cuenta: false);
        var r = await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var inc = (await r.Content.ReadFromJsonAsync<Inc>())!;
        Assert.Equal(10, inc.Dias);
        Assert.Equal("Registrada", inc.Estado);
        var periodo = Assert.Single(await Periodos(d, p));
        Assert.Equal(inc.PeriodoNoComputableId, periodo.Id);
        Assert.Equal(TipoPeriodoNoComputable.Incapacidad, periodo.Tipo);
        Assert.Equal(Ini, periodo.Desde);
        Assert.Equal(Fin, periodo.Hasta);
        var lista = (await c.GetFromJsonAsync<List<Inc>>($"/personas/{p}/incapacidades"))!;
        Assert.Contains(lista, x => x.Id == inc.Id);
    }

    [Fact]
    public async Task Tipo_que_cuenta_no_crea_periodo()
    {
        var (d, inst, p, c) = await Entorno("ir-b");
        var t = await Tipo(d, inst, "C", cuenta: true);
        var r = await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Null((await r.Content.ReadFromJsonAsync<Inc>())!.PeriodoNoComputableId);
        Assert.Empty(await Periodos(d, p));
    }

    [Fact]
    public async Task Un_solo_dia_cuenta_como_uno()
    {
        var (d, inst, p, c) = await Entorno("ir-b1");
        var t = await Tipo(d, inst, "C", cuenta: true);
        var r = await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t, ini: Ini, fin: Ini));
        Assert.Equal(1, (await r.Content.ReadFromJsonAsync<Inc>())!.Dias);
    }

    [Fact]
    public async Task Fechas_invertidas_o_boleta_vacia_dan_400()
    {
        var (d, inst, p, c) = await Entorno("ir-c");
        var t = await Tipo(d, inst, "C", cuenta: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t, ini: Fin, fin: Ini))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t, boleta: "  "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t, boleta: null))).StatusCode);
        Assert.Empty(await Periodos(d, p));
    }

    [Fact]
    public async Task Textos_demasiado_largos_dan_400_y_no_500()
    {
        var (d, inst, p, c) = await Entorno("ir-len");
        var t = await Tipo(d, inst, "C", cuenta: true);
        var url = $"/personas/{p}/incapacidades";
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, new Alta(t, "B-1", Ini, Fin, new string('d', 501), null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, Nueva(t, new string('b', 101)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, new Alta(t, "B-1", Ini, Fin, null, null, new string('o', 1001)))).StatusCode);
        Assert.Empty(await Periodos(d, p));
    }

    [Fact]
    public async Task Tipo_inexistente_400_e_inactivo_409()
    {
        var (d, inst, p, c) = await Entorno("ir-t");
        var inactivo = await Tipo(d, inst, "I", cuenta: true, activo: false);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(999999))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(inactivo))).StatusCode);
    }

    [Fact]
    public async Task Origen_valido_se_acepta_y_el_de_otra_persona_o_inexistente_da_400()
    {
        var (d, inst, p, c) = await Entorno("ir-o");
        var otra = await VacSiembra.Persona(d, inst, "ir-o2", null, conPrograma: false);
        var t = await Tipo(d, inst, "C", cuenta: true);
        var propia = (await (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t))).Content.ReadFromJsonAsync<Inc>())!;
        var ajena = (await (await c.PostAsJsonAsync($"/personas/{otra}/incapacidades", Nueva(t, "B-X"))).Content.ReadFromJsonAsync<Inc>())!;

        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t, "B-2", origen: propia.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t, "B-3", origen: ajena.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t, "B-4", origen: 999999))).StatusCode);
    }

    [Fact]
    public async Task Anular_sin_motivo_400_y_ya_anulada_409()
    {
        var (d, inst, p, c) = await Entorno("ir-d");
        var t = await Tipo(d, inst, "C", cuenta: true);
        var inc = (await (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t))).Content.ReadFromJsonAsync<Inc>())!;
        var url = $"/personas/{p}/incapacidades/{inc.Id}/anular";

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, new Anul("  "))).StatusCode);
        var ok = await c.PostAsJsonAsync(url, new Anul("Boleta errada"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var anulada = (await ok.Content.ReadFromJsonAsync<Inc>())!;
        Assert.Equal("Anulada", anulada.Estado);
        Assert.Equal("Boleta errada", anulada.MotivoAnulacion);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(url, new Anul("otra vez"))).StatusCode);
    }

    [Fact]
    public async Task Anular_con_periodo_lo_borra()
    {
        var (d, inst, p, c) = await Entorno("ir-e");
        var t = await Tipo(d, inst, "NC", cuenta: false);
        var inc = (await (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t))).Content.ReadFromJsonAsync<Inc>())!;
        Assert.Single(await Periodos(d, p));
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades/{inc.Id}/anular", new Anul("Error"))).StatusCode);
        Assert.Empty(await Periodos(d, p));
    }

    [Fact]
    public async Task Anular_incapacidad_de_otra_persona_da_404()
    {
        var (d, inst, p, c) = await Entorno("ir-f");
        var otra = await VacSiembra.Persona(d, inst, "ir-f2", null, conPrograma: false);
        var t = await Tipo(d, inst, "C", cuenta: true);
        var inc = (await (await c.PostAsJsonAsync($"/personas/{otra}/incapacidades", Nueva(t))).Content.ReadFromJsonAsync<Inc>())!;
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades/{inc.Id}/anular", new Anul("x"))).StatusCode);
    }

    [Fact]
    public async Task Fuera_de_poblacion_404_y_sin_permiso_403()
    {
        var (d, inst, p, rh) = await Entorno("ir-g");
        var t = await Tipo(d, inst, "C", cuenta: true);
        var inc = (await (await rh.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t))).Content.ReadFromJsonAsync<Inc>())!;

        var sin = d.Cliente(await d.UsuarioPoblacion(inst, "sin@ir-g.test", null, ("incapacidades", "registrar")), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await sin.GetAsync($"/personas/{p}/incapacidades")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sin.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t, "B-9"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sin.PostAsJsonAsync($"/personas/{p}/incapacidades/{inc.Id}/anular", new Anul("x"))).StatusCode);

        var sinPermiso = d.Cliente(await d.UsuarioPoblacion(inst, "np@ir-g.test", null, ("personas", "ver.todas")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync($"/personas/{p}/incapacidades")).StatusCode);
    }

    [Fact]
    public async Task Me_lista_solo_lo_propio()
    {
        var (d, inst, p, rh) = await Entorno("ir-h");
        var otra = await VacSiembra.Persona(d, inst, "ir-h2", null, conPrograma: false);
        var t = await Tipo(d, inst, "C", cuenta: true);
        var propia = (await (await rh.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t))).Content.ReadFromJsonAsync<Inc>())!;
        var ajena = (await (await rh.PostAsJsonAsync($"/personas/{otra}/incapacidades", Nueva(t, "B-X"))).Content.ReadFromJsonAsync<Inc>())!;

        var yo = d.Cliente(await d.UsuarioPoblacion(inst, "yo@ir-h.test", p), inst);
        var lista = (await yo.GetFromJsonAsync<List<Inc>>("/me/incapacidades"))!;
        Assert.Contains(lista, x => x.Id == propia.Id);
        Assert.DoesNotContain(lista, x => x.Id == ajena.Id);
        // Solo lectura: no hay escritura bajo /me.
        Assert.NotEqual(HttpStatusCode.Created, (await yo.PostAsJsonAsync("/me/incapacidades", Nueva(t))).StatusCode);
    }

    [Fact]
    public async Task Me_sin_persona_ligada_409()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("ir-i");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@ir-i.test", null), inst);
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync("/me/incapacidades")).StatusCode);
    }

    private record TipoDtoP(long Id, string Codigo, bool Activo);

    [Fact]
    public async Task Tipos_activos_los_ve_quien_solo_registra_y_sin_permiso_es_403()
    {
        var (d, inst, _, c) = await Entorno("ir-tp");
        var act = await Tipo(d, inst, "ACT", cuenta: true);
        var ina = await Tipo(d, inst, "INA", cuenta: true, activo: false);
        var r = await c.GetAsync("/incapacidades/tipos?soloActivos=true");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var lista = (await r.Content.ReadFromJsonAsync<List<TipoDtoP>>())!;
        Assert.Contains(lista, x => x.Id == act);
        Assert.DoesNotContain(lista, x => x.Id == ina);
        Assert.All(lista, x => Assert.True(x.Activo));
        var sinPermiso = d.Cliente(await d.UsuarioPoblacion(inst, "np@ir-tp.test", null, ("personas", "ver.todas")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync("/incapacidades/tipos?soloActivos=true")).StatusCode);
    }

    private record IncConTipo(long Id, string TipoNombre, string Emisora);

    [Fact]
    public async Task Incapacidad_de_un_tipo_desactivado_conserva_nombre_y_emisora_en_la_lista()
    {
        var (d, inst, p, c) = await Entorno("ir-tn");
        var t = await Tipo(d, inst, "TN", cuenta: true);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/incapacidades", Nueva(t))).StatusCode);
        await using (var db = d.Admin())
        {
            var tipo = await db.TiposIncapacidad.FirstAsync(x => x.Id == t);
            tipo.Activo = false;
            await db.SaveChangesAsync();
        }
        var lista = (await c.GetFromJsonAsync<List<IncConTipo>>($"/personas/{p}/incapacidades"))!;
        var x = Assert.Single(lista);
        Assert.Equal("TTN", x.TipoNombre);
        Assert.Equal("CCSS", x.Emisora);
    }
}
