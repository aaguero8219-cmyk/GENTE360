using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Organigrama;

namespace Gente360.Pruebas.Integracion;

/// <summary>Deteccion de huecos del organigrama (Inc 21): unidades activas sin jefatura vigente o sin tipo.</summary>
public class OrganigramaHuecosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static async Task<long> Tipo(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var t = new TipoUnidad { InstitucionId = inst, Codigo = "DIR", Nombre = "Direcci\u00f3n", NivelDefault = 1 };
        db.TiposUnidad.Add(t);
        await db.SaveChangesAsync();
        return t.Id;
    }

    private static async Task<long> Unidad(DatosTenant d, long inst, string codigo, long? tipo, bool activo = true)
    {
        await using var db = d.Admin();
        var u = new Gente360.Dominio.Catalogos.Unidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo, TipoUnidadId = tipo, Activo = activo };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task Jefatura(DatosTenant d, long inst, long unidad, string n, DateOnly? hasta = null)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "hz-" + n,
            Nombre = "N" + n, PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        db.JefaturasUnidad.Add(new JefaturaUnidad { InstitucionId = inst, UnidadId = unidad, PersonaId = p.Id, VigenciaDesde = new DateOnly(2020, 1, 1), VigenciaHasta = hasta, FechaCreacion = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    private static async Task<List<(long Id, string Tipo)>> Huecos(HttpClient c)
    {
        var r = await c.GetAsync("/organigrama/huecos");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Select(e => (e.GetProperty("unidadId").GetInt64(), e.GetProperty("tipo").GetString()!)).ToList();
    }

    [Fact]
    public async Task Lista_unidades_sin_jefatura_y_sin_tipo_y_omite_las_completas_e_inactivas()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("huecos-ok");
        var tipo = await Tipo(d, inst);
        var a = await Unidad(d, inst, "A", tipo);
        await Jefatura(d, inst, a, "a");
        var b = await Unidad(d, inst, "B", tipo);
        var c = await Unidad(d, inst, "C", null);
        await Jefatura(d, inst, c, "c");
        var inactiva = await Unidad(d, inst, "D", tipo, activo: false);

        var cli = d.Cliente(await d.Usuario(inst, "v@huecos-ok.test", permisos: ("organigrama", "ver")), inst);
        var h = await Huecos(cli);

        Assert.Contains((b, "SinJefatura"), h);
        Assert.Contains((c, "SinTipo"), h);
        Assert.DoesNotContain(h, x => x.Id == a);
        Assert.DoesNotContain(h, x => x.Id == inactiva);
        Assert.DoesNotContain((c, "SinJefatura"), h);
    }

    [Fact]
    public async Task Jefatura_cuyo_hasta_es_hoy_ya_no_es_vigente_y_sale_como_hueco()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("huecos-vencida");
        var tipo = await Tipo(d, inst);
        var hoy = new Gente360.Infraestructura.Comun.RelojCR(TimeProvider.System).HoyCR();
        var vencida = await Unidad(d, inst, "V", tipo);
        await Jefatura(d, inst, vencida, "v", hasta: hoy); // [desde,hasta): hasta == hoy ya no cubre hoy
        var vigente = await Unidad(d, inst, "W", tipo);
        await Jefatura(d, inst, vigente, "w", hasta: hoy.AddDays(1));

        var cli = d.Cliente(await d.Usuario(inst, "v@huecos-vencida.test", permisos: ("organigrama", "ver")), inst);
        var h = await Huecos(cli);

        Assert.Contains((vencida, "SinJefatura"), h);
        Assert.DoesNotContain((vigente, "SinJefatura"), h);
    }

    [Fact]
    public async Task No_filtra_huecos_ajenos_y_exige_permiso()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("huecos-iso");
        var u = await Unidad(d, inst, "X", null);
        var otra = await d.Institucion("huecos-iso-otra");

        var ajeno = d.Cliente(await d.Usuario(otra, "v@huecos-iso-otra.test", permisos: ("organigrama", "ver")), otra);
        Assert.DoesNotContain(await Huecos(ajeno), x => x.Id == u);

        var sinPermiso = d.Cliente(await d.Usuario(inst, "n@huecos-iso.test"), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync("/organigrama/huecos")).StatusCode);
    }
}
