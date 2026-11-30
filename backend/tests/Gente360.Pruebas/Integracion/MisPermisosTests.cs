using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Permisos;

namespace Gente360.Pruebas.Integracion;

public class MisPermisosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private record Alta(long? TipoPermisoId, DateOnly? FechaDesde, DateOnly? FechaHasta, DateOnly? Fecha,
        TimeOnly? HoraInicio, TimeOnly? HoraFin, string? Justificacion);
    private record Sol(long Id, long PersonaId, long TipoPermisoId, decimal Cantidad, string Estado);
    private record Saldo(long TipoPermisoId, decimal? Tope, decimal Consumido, decimal? Disponible, bool TieneTope);

    private static async Task<long> Tipo(DatosTenant d, long inst, string codigo, decimal? tope = null)
    {
        await using var db = d.Admin();
        var t = new TipoPermiso
        {
            InstitucionId = inst, Nombre = "T" + codigo, Codigo = codigo, ConGoce = true,
            UnidadMedida = UnidadMedidaPermiso.Dias, TopeAnual = tope, Activo = true,
        };
        db.TiposPermiso.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static Alta Dias(long tipo) => new(tipo, Lun, Vie, null, null, null, null);

    private async Task<(DatosTenant D, long Inst, long Persona, HttpClient C)> Entorno(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var persona = await VacSiembra.Persona(d, inst, codigo, null, conPrograma: false);
        var u = await d.UsuarioPoblacion(inst, "yo@" + codigo + ".test", persona);
        return (d, inst, persona, d.Cliente(u, inst));
    }

    [Fact]
    public async Task Crea_la_propia_solicitud_201_y_aparece_en_la_lista()
    {
        var (d, inst, persona, c) = await Entorno("mp-crea");
        var t = await Tipo(d, inst, "D");
        var r = await c.PostAsJsonAsync("/me/permisos", Dias(t));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var s = (await r.Content.ReadFromJsonAsync<Sol>())!;
        Assert.Equal(persona, s.PersonaId);
        Assert.Equal(5, s.Cantidad);
        Assert.Equal("Solicitada", s.Estado);
        var lista = (await c.GetFromJsonAsync<List<Sol>>("/me/permisos/solicitudes"))!;
        Assert.Contains(lista, x => x.Id == s.Id);
    }

    [Fact]
    public async Task Usuario_sin_persona_ligada_recibe_409()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mp-nolig");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@mp-nolig.test", null), inst);
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync("/me/permisos/saldos")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync("/me/permisos/solicitudes")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/me/permisos", Dias(1))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync("/me/permisos/1/cancelar", null)).StatusCode);
    }

    [Fact]
    public async Task Solo_ve_y_cancela_lo_propio()
    {
        var (d, inst, persona, c) = await Entorno("mp-ajena");
        var t = await Tipo(d, inst, "D");
        var otra = await VacSiembra.Persona(d, inst, "mp-ajena-o", null, conPrograma: false);
        var rh = d.Cliente(await d.UsuarioPoblacion(inst, "rh@mp-ajena.test", null,
            ("personas", "ver"), ("expediente", "editar"), ("personas", "ver.todas")), inst);
        var ajena = (await (await rh.PostAsJsonAsync($"/personas/{otra}/permisos", Dias(t))).Content.ReadFromJsonAsync<Sol>())!;
        var propia = (await (await c.PostAsJsonAsync("/me/permisos", Dias(t))).Content.ReadFromJsonAsync<Sol>())!;

        Assert.DoesNotContain((await c.GetFromJsonAsync<List<Sol>>("/me/permisos/solicitudes"))!, x => x.Id == ajena.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/me/permisos/{ajena.Id}/cancelar", null)).StatusCode);
        var ok = await c.PostAsync($"/me/permisos/{propia.Id}/cancelar", null);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("Cancelada", (await ok.Content.ReadFromJsonAsync<Sol>())!.Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/me/permisos/{propia.Id}/cancelar", null)).StatusCode);
        Assert.Equal("Solicitada", (await rh.GetFromJsonAsync<List<Sol>>($"/personas/{otra}/permisos"))!.Single(x => x.Id == ajena.Id).Estado);
    }

    [Fact]
    public async Task Saldos_propios_reflejan_la_reserva_y_se_liberan_al_cancelar()
    {
        var (d, inst, _, c) = await Entorno("mp-saldo");
        var t = await Tipo(d, inst, "D", tope: 10);
        var antes = (await c.GetFromJsonAsync<List<Saldo>>("/me/permisos/saldos?anio=2027"))!.Single(x => x.TipoPermisoId == t);
        Assert.Equal(10, antes.Disponible);
        var sol = (await (await c.PostAsJsonAsync("/me/permisos", Dias(t))).Content.ReadFromJsonAsync<Sol>())!;
        var durante = (await c.GetFromJsonAsync<List<Saldo>>("/me/permisos/saldos?anio=2027"))!.Single(x => x.TipoPermisoId == t);
        Assert.Equal(5, durante.Disponible);
        await c.PostAsync($"/me/permisos/{sol.Id}/cancelar", null);
        var despues = (await c.GetFromJsonAsync<List<Saldo>>("/me/permisos/saldos?anio=2027"))!.Single(x => x.TipoPermisoId == t);
        Assert.Equal(10, despues.Disponible);
    }
}
