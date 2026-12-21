using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Organigrama;
using Microsoft.EntityFrameworkCore;
using static Gente360.Pruebas.Integracion.VacSiembra;

namespace Gente360.Pruebas.Integracion;

/// <summary>API de la cadena de aprobadores y del arbol del organigrama (Inc 21, T4).</summary>
public class AprobadoresApiTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record PasoDto(int Orden, long? UnidadId, string Rol, long? PersonaTitularId, long? PersonaEfectivaId, bool EsSuplente, string? Nota);
    private sealed record CadenaDto(string Tramite, long SolicitanteId, DateOnly Fecha, List<PasoDto> Pasos, bool TieneHuecos);
    private sealed record JefeDto(long PersonaId, string Nombre);
    private sealed record TipoDto(string Codigo, string Nombre);
    private sealed record NodoDto(long Id, string Codigo, string Nombre, long? PadreId, TipoDto? Tipo, int NivelJerarquico, JefeDto? Jefatura, List<NodoDto> Hijos);

    private static async Task Jefatura(DatosTenant d, long inst, long unidad, long persona)
    {
        await using var db = d.Admin();
        db.JefaturasUnidad.Add(new JefaturaUnidad { InstitucionId = inst, UnidadId = unidad, PersonaId = persona, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Devuelve_la_cadena_con_permiso_organigrama_ver()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("apr-cadena");
        var r = await VacSiembra.Unidad(d, inst, "R", null);
        var h = await VacSiembra.Unidad(d, inst, "H", r);
        var jr = await VacSiembra.Persona(d, inst, "apr-jr", r, false);
        var jh = await VacSiembra.Persona(d, inst, "apr-jh", h, false);
        var sol = await VacSiembra.Persona(d, inst, "apr-s", h, false);
        await Jefatura(d, inst, r, jr);
        await Jefatura(d, inst, h, jh);
        var c = d.Cliente(await d.Usuario(inst, "v@apr-cadena.test", permisos: ("organigrama", "ver")), inst);

        var cadena = await c.GetFromJsonAsync<CadenaDto>($"/aprobadores?tramite=vacaciones&solicitante={sol}&fecha=2026-06-15");

        Assert.False(cadena!.TieneHuecos);
        Assert.Equal([jh, jr], cadena.Pasos.Select(p => p.PersonaEfectivaId!.Value));
        Assert.Equal(new DateOnly(2026, 6, 15), cadena.Fecha);
    }

    [Fact]
    public async Task Sin_permiso_ni_alcance_no_se_ve_y_persona_inexistente_es_404()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("apr-gate");
        var r = await VacSiembra.Unidad(d, inst, "R", null);
        var otra = await VacSiembra.Unidad(d, inst, "O", null);
        var sol = await VacSiembra.Persona(d, inst, "apr-g1", r, false);
        var sin = d.Cliente(await d.UsuarioPoblacion(inst, "n@apr-gate.test", null), inst);
        var ver = d.Cliente(await d.Usuario(inst, "v@apr-gate.test", permisos: ("organigrama", "ver")), inst);

        Assert.Equal(HttpStatusCode.NotFound, (await sin.GetAsync($"/aprobadores?tramite=vacaciones&solicitante={sol}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ver.GetAsync("/aprobadores?tramite=vacaciones&solicitante=999999")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ver.GetAsync($"/aprobadores?tramite=&solicitante={sol}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ver.GetAsync($"/aprobadores?tramite=vacaciones&solicitante={sol}")).StatusCode);
    }

    [Fact]
    public async Task Otra_institucion_no_ve_la_persona()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("apr-iso-a");
        var b = await d.Institucion("apr-iso-b");
        var ua = await VacSiembra.Unidad(d, a, "R", null);
        var sol = await VacSiembra.Persona(d, a, "apr-iso", ua, false);
        var cb = d.Cliente(await d.Usuario(b, "v@apr-iso-b.test", permisos: ("organigrama", "ver")), b);

        Assert.Equal(HttpStatusCode.NotFound, (await cb.GetAsync($"/aprobadores?tramite=vacaciones&solicitante={sol}")).StatusCode);
    }

    [Fact]
    public async Task Arbol_devuelve_unidades_con_tipo_nivel_y_jefatura_vigente()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("apr-arbol");
        var r = await VacSiembra.Unidad(d, inst, "R", null);
        var h = await VacSiembra.Unidad(d, inst, "H", r);
        var jr = await VacSiembra.Persona(d, inst, "apr-ar", r, false);
        await Jefatura(d, inst, r, jr);
        await using (var db = d.Admin())
        {
            var t = new TipoUnidad { InstitucionId = inst, Codigo = "DIR", Nombre = "Direccion", NivelDefault = 1 };
            db.TiposUnidad.Add(t);
            await db.SaveChangesAsync();
            var u = await db.Unidades.SingleAsync(x => x.Id == r);
            u.TipoUnidadId = t.Id; u.NivelJerarquico = 1;
            await db.SaveChangesAsync();
        }
        var c = d.Cliente(await d.UsuarioPoblacion(inst, "x@apr-arbol.test", null), inst); // lectura libre autenticada

        var arbol = await c.GetFromJsonAsync<List<NodoDto>>("/organigrama/arbol");

        var raiz = Assert.Single(arbol!);
        Assert.Equal(r, raiz.Id);
        Assert.Equal("DIR", raiz.Tipo!.Codigo);
        Assert.Equal(1, raiz.NivelJerarquico);
        Assert.Equal(jr, raiz.Jefatura!.PersonaId);
        var hijo = Assert.Single(raiz.Hijos);
        Assert.Equal(h, hijo.Id);
        Assert.Null(hijo.Jefatura);
        Assert.Null(hijo.Tipo);
    }
}
