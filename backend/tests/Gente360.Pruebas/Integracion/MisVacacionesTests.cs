using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Vacaciones;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

public class MisVacacionesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Lun = new(2027, 3, 1);
    private static readonly DateOnly Vie = new(2027, 3, 5);

    private async Task<(DatosTenant D, long Inst, long Persona, long Unidad, HttpClient C)> Entorno(string codigo, bool conPrograma = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var unidad = await VacSiembra.Unidad(d, inst, "U", null);
        var persona = await VacSiembra.Persona(d, inst, codigo, unidad, conPrograma);
        var u = await d.UsuarioPoblacion(inst, "yo@" + codigo + ".test", persona);
        return (d, inst, persona, unidad, d.Cliente(u, inst));
    }

    [Fact]
    public async Task Saldo_del_propio_funcionario()
    {
        var (_, _, _, _, c) = await Entorno("mv-saldo");
        var s = (await c.GetFromJsonAsync<VacSiembra.SaldoDto>("/me/vacaciones/saldo"))!;
        Assert.True(s.TienePrograma);
        Assert.True(s.TotalDisponible > 0);
    }

    [Fact]
    public async Task Crea_la_propia_solicitud_y_aparece_en_la_lista_y_en_la_bandeja_del_aprobador()
    {
        var (d, inst, persona, unidad, c) = await Entorno("mv-crea");
        var aprobadora = await VacSiembra.Persona(d, inst, "mv-crea-ap", null, false);
        await VacSiembra.Aprobador(d, inst, unidad, aprobadora);
        var ap = d.Cliente(await d.UsuarioPoblacion(inst, "ap@mv-crea.test", aprobadora), inst);

        var r = await c.PostAsJsonAsync("/me/vacaciones", new VacSiembra.AltaDto(Lun, Vie));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var sol = (await r.Content.ReadFromJsonAsync<VacSiembra.SolDto>())!;
        Assert.Equal(persona, sol.PersonaId);
        Assert.Equal(5, sol.DiasHabiles);
        var lista = (await c.GetFromJsonAsync<List<VacSiembra.SolDto>>("/me/vacaciones"))!;
        Assert.Contains(lista, x => x.Id == sol.Id);
        var bandeja = (await ap.GetFromJsonAsync<VacSiembra.BandejaDto>("/vacaciones/bandeja"))!;
        Assert.Contains(bandeja.Items, i => i.Id == sol.Id);
    }

    [Fact]
    public async Task Aplica_las_mismas_reglas_que_la_alta_de_RH()
    {
        var (_, _, _, _, c) = await Entorno("mv-reglas");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await c.PostAsJsonAsync("/me/vacaciones", new VacSiembra.AltaDto(Vie, Lun))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await c.PostAsJsonAsync("/me/vacaciones", new VacSiembra.AltaDto(Lun, new DateOnly(2028, 2, 28)))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/me/vacaciones", new VacSiembra.AltaDto(Lun, Vie))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/me/vacaciones", new VacSiembra.AltaDto(Lun, Vie))).StatusCode); // solape
    }

    [Fact]
    public async Task Cancela_la_propia_solicitud_y_no_la_ajena()
    {
        var (d, inst, persona, _, c) = await Entorno("mv-canc");
        var otra = await VacSiembra.Persona(d, inst, "mv-canc-o", null);
        var ajena = await VacSiembra.Solicitud(d, inst, otra, Lun, Vie, 5);
        var propia = await VacSiembra.Solicitud(d, inst, persona, Lun, Vie, 5);

        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync($"/me/vacaciones/{ajena}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync($"/me/vacaciones/{propia}/cancelar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/me/vacaciones/{propia}/cancelar", null)).StatusCode);
        await using var db = d.Admin();
        Assert.Equal(EstadoSolicitud.Cancelada, (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == propia)).Estado);
        Assert.Equal(EstadoSolicitud.Solicitada, (await db.SolicitudesVacaciones.SingleAsync(x => x.Id == ajena)).Estado);
    }

    [Fact]
    public async Task Usuario_sin_persona_ligada_recibe_409()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("mv-nolig");
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@mv-nolig.test", null), inst);
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync("/me/vacaciones/saldo")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync("/me/vacaciones")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/me/vacaciones", new VacSiembra.AltaDto(Lun, Vie))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync("/me/vacaciones/1/cancelar", null)).StatusCode);
    }
}
