using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Permisos;

namespace Gente360.Pruebas.Integracion;

public class PermisosSolicitudTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    // 2027-03-01 es lunes.
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private record Alta(long? TipoPermisoId, DateOnly? FechaDesde, DateOnly? FechaHasta, DateOnly? Fecha,
        TimeOnly? HoraInicio, TimeOnly? HoraFin, string? Justificacion);
    private record Sol(long Id, long PersonaId, long TipoPermisoId, decimal Cantidad, string Estado);
    private record Saldo(long TipoPermisoId, string Nombre, decimal? Tope, decimal Consumido, decimal? Disponible, bool TieneTope);

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient Rh)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await VacSiembra.Persona(d, inst, codigo, null, conPrograma: false);
        var rh = await d.UsuarioPoblacion(inst, "rh@" + codigo + ".test", null,
            ("personas", "ver"), ("expediente", "editar"), ("personas", "ver.todas"));
        return (d, inst, persona, d.Cliente(rh, inst));
    }

    private static async Task<long> Tipo(DatosTenant d, long inst, string codigo, UnidadMedidaPermiso unidad,
        decimal? tope = null, bool justif = false, bool activo = true)
    {
        await using var db = d.Admin();
        var t = new TipoPermiso
        {
            InstitucionId = inst, Nombre = "T" + codigo, Codigo = codigo, ConGoce = true, UnidadMedida = unidad,
            TopeAnual = tope, RequiereJustificacion = justif, Activo = activo,
        };
        db.TiposPermiso.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static Alta Dias(long tipo, DateOnly desde, DateOnly hasta, string? j = null) => new(tipo, desde, hasta, null, null, null, j);
    private static Alta Horas(long tipo, DateOnly fecha, string ini, string fin, string? j = null) =>
        new(tipo, null, null, fecha, TimeOnly.Parse(ini), TimeOnly.Parse(fin), j);

    [Fact]
    public async Task Tipo_dias_lunes_a_viernes_cantidad_5_y_201()
    {
        var (d, inst, p, c) = await Entorno("ps-a");
        var t = await Tipo(d, inst, "D", UnidadMedidaPermiso.Dias);
        var r = await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Vie));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<Sol>())!;
        Assert.Equal(5, s.Cantidad);
        Assert.Equal("Solicitada", s.Estado);
        var lista = await c.GetFromJsonAsync<List<Sol>>($"/personas/{p}/permisos");
        Assert.Contains(lista!, x => x.Id == s.Id);
    }

    [Fact]
    public async Task Tipo_dias_sin_dias_habiles_o_invertido_400()
    {
        var (d, inst, p, c) = await Entorno("ps-b");
        var t = await Tipo(d, inst, "D", UnidadMedidaPermiso.Dias);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, new DateOnly(2027, 3, 6), new DateOnly(2027, 3, 7)))).StatusCode);
        await VacSiembra.Feriado(d, inst, new DateOnly(2027, 3, 9));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, new DateOnly(2027, 3, 9), new DateOnly(2027, 3, 9)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Vie, Lun))).StatusCode);
    }

    [Fact]
    public async Task Tipo_horas_0800_a_1030_cantidad_2_5()
    {
        var (d, inst, p, c) = await Entorno("ps-c");
        var t = await Tipo(d, inst, "H", UnidadMedidaPermiso.Horas);
        var r = await c.PostAsJsonAsync($"/personas/{p}/permisos", Horas(t, Lun, "08:00", "10:30"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(2.5m, (await r.Content.ReadFromJsonAsync<Sol>())!.Cantidad);
    }

    [Fact]
    public async Task Tipo_horas_fin_no_posterior_a_inicio_400()
    {
        var (d, inst, p, c) = await Entorno("ps-d");
        var t = await Tipo(d, inst, "H", UnidadMedidaPermiso.Horas);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Horas(t, Lun, "10:00", "10:00"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Horas(t, Lun, "11:00", "09:00"))).StatusCode);
    }

    [Fact]
    public async Task Requiere_justificacion_sin_texto_400_con_texto_201()
    {
        var (d, inst, p, c) = await Entorno("ps-e");
        var t = await Tipo(d, inst, "J", UnidadMedidaPermiso.Dias, justif: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Lun))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Lun, "   "))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Lun, "Motivo"))).StatusCode);
    }

    [Fact]
    public async Task Justificacion_mayor_a_1000_caracteres_400_no_500()
    {
        var (d, inst, p, c) = await Entorno("ps-l");
        var t = await Tipo(d, inst, "L", UnidadMedidaPermiso.Dias, justif: true);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Lun, new string('x', 1001)))).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Lun, new string('x', 1000)))).StatusCode);
    }

    [Fact]
    public async Task Solape_con_otra_vigente_409()
    {
        var (d, inst, p, c) = await Entorno("ps-f");
        var t = await Tipo(d, inst, "D", UnidadMedidaPermiso.Dias);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Vie))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Vie, new DateOnly(2027, 3, 9)))).StatusCode);
    }

    [Fact]
    public async Task Excede_el_tope_409()
    {
        var (d, inst, p, c) = await Entorno("ps-g");
        var t = await Tipo(d, inst, "T", UnidadMedidaPermiso.Dias, tope: 3);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Vie))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, new DateOnly(2027, 3, 3)))).StatusCode);
    }

    [Fact]
    public async Task Tipo_inactivo_o_inexistente_409()
    {
        var (d, inst, p, c) = await Entorno("ps-h");
        var t = await Tipo(d, inst, "I", UnidadMedidaPermiso.Dias, activo: false);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Lun))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(999999, Lun, Lun))).StatusCode);
    }

    [Fact]
    public async Task Fuera_de_alcance_404()
    {
        var (d, inst, p, _) = await Entorno("ps-i");
        var t = await Tipo(d, inst, "D", UnidadMedidaPermiso.Dias);
        var u = await d.UsuarioPoblacion(inst, "sin@ps-i.test", null, ("personas", "ver"), ("expediente", "editar"));
        var c = d.Cliente(u, inst);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{p}/permisos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{p}/permisos/saldos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, Lun))).StatusCode);
    }

    [Fact]
    public async Task Saldos_refleja_el_consumo_y_cancelar_lo_libera()
    {
        var (d, inst, p, c) = await Entorno("ps-j");
        var t = await Tipo(d, inst, "S", UnidadMedidaPermiso.Dias, tope: 10);
        var r = await c.PostAsJsonAsync($"/personas/{p}/permisos", Dias(t, Lun, new DateOnly(2027, 3, 2)));
        var s = (await r.Content.ReadFromJsonAsync<Sol>())!;

        var saldos = (await c.GetFromJsonAsync<List<Saldo>>($"/personas/{p}/permisos/saldos?anio=2027"))!;
        var x = Assert.Single(saldos, v => v.TipoPermisoId == t);
        Assert.True(x.TieneTope);
        Assert.Equal(2, x.Consumido);
        Assert.Equal(8, x.Disponible);

        var cancel = await c.PostAsync($"/personas/{p}/permisos/{s.Id}/cancelar", null);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal("Cancelada", (await cancel.Content.ReadFromJsonAsync<Sol>())!.Estado);
        var despues = (await c.GetFromJsonAsync<List<Saldo>>($"/personas/{p}/permisos/saldos?anio=2027"))!;
        Assert.Equal(0, despues.Single(v => v.TipoPermisoId == t).Consumido);
        // Ya terminal: segunda cancelacion -> 409.
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/personas/{p}/permisos/{s.Id}/cancelar", null)).StatusCode);
    }

    [Fact]
    public async Task Saldos_omite_tipos_inactivos()
    {
        var (d, inst, p, c) = await Entorno("ps-k");
        var activo = await Tipo(d, inst, "A", UnidadMedidaPermiso.Dias, tope: 5);
        var inactivo = await Tipo(d, inst, "B", UnidadMedidaPermiso.Dias, tope: 5, activo: false);
        var saldos = (await c.GetFromJsonAsync<List<Saldo>>($"/personas/{p}/permisos/saldos"))!;
        Assert.Contains(saldos, v => v.TipoPermisoId == activo);
        Assert.DoesNotContain(saldos, v => v.TipoPermisoId == inactivo);
    }
}
