using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Expediente.Incapacidades;
using Gente360.Dominio.Permisos;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Gente360.Pruebas.Integracion;

/// <summary>Endpoints /reportes/* (resumen JSON): gate reportes.ver, forma del JSON, anio por defecto y no-fuga entre instituciones.</summary>
public class ReportesEndpointsTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Hoy = new(2031, 7, 4);

    private sealed class RelojFijo(DateOnly hoy) : IReloj
    {
        public DateOnly HoyCR() => hoy;
    }

    private sealed record Mundo(HttpClient CA, HttpClient SinPermiso, long InstA, long InstB);

    private static readonly string[] Rutas =
        ["/reportes/dotacion", "/reportes/vacaciones", "/reportes/permisos", "/reportes/incapacidades", "/reportes/atestados"];

    private static Persona NuevaPersona(long inst, string id, EstadoPersona estado) => new()
    {
        InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = id,
        Nombre = "Ana", PrimerApellido = "Mora", SegundoApellido = "Rojas", Estado = estado,
        FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
    };

    /// <summary>Siembra una institucion con N personas activas, un permiso y una incapacidad del anio de Hoy, y un idioma pendiente.</summary>
    private static async Task SembrarInst(DatosTenant d, long inst, string tag, int activos, decimal dias, int diasInc)
    {
        await using var db = d.Admin();
        var personas = Enumerable.Range(1, activos).Select(i => NuevaPersona(inst, $"{tag}-{i}", EstadoPersona.Activo)).ToList();
        db.Personas.AddRange(personas);
        await db.SaveChangesAsync();
        var p = personas[0];

        var tp = new TipoPermiso { InstitucionId = inst, Nombre = "Dias " + tag, Codigo = "D", UnidadMedida = UnidadMedidaPermiso.Dias, ConGoce = true };
        db.TiposPermiso.Add(tp);
        var ti = new TipoIncapacidad { InstitucionId = inst, Nombre = "Enf " + tag, Codigo = "ENF", Emisora = EmisoraIncapacidad.CCSS };
        db.TiposIncapacidad.Add(ti);
        await db.SaveChangesAsync();
        db.SolicitudesPermiso.Add(new SolicitudPermiso
        {
            InstitucionId = inst, PersonaId = p.Id, TipoPermisoId = tp.Id, FechaDesde = new DateOnly(Hoy.Year, 3, 2), FechaHasta = new DateOnly(Hoy.Year, 3, 3),
            Cantidad = dias, Estado = EstadoSolicitudPermiso.Aprobada, SolicitadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        });
        db.Incapacidades.Add(new Incapacidad
        {
            InstitucionId = inst, PersonaId = p.Id, TipoIncapacidadId = ti.Id, Boleta = "B", FechaInicio = new DateOnly(Hoy.Year, 2, 2),
            FechaFin = new DateOnly(Hoy.Year, 2, 2).AddDays(diasInc - 1), Dias = diasInc, Estado = EstadoIncapacidad.Registrada,
            CreadoPor = 1, FechaCreacion = DateTimeOffset.UtcNow,
        });
        db.Idiomas.Add(new Idioma { InstitucionId = inst, PersonaId = p.Id, Nombre = "Ingles", Nivel = NivelMcer.B2, FechaCreacion = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    private async Task<Mundo> Armar(string tag)
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("rep-e-a-" + tag);
        var b = await d.Institucion("rep-e-b-" + tag);
        await SembrarInst(d, a, "rea" + tag, 2, 4m, 3);
        await SembrarInst(d, b, "reb" + tag, 7, 90m, 40);
        var actor = await d.UsuarioPoblacion(a, "rh@rep-e-a-" + tag + ".test", null, ("reportes", "ver"));
        var sin = await d.UsuarioPoblacion(a, "sin@rep-e-a-" + tag + ".test", null, ("personas", "ver.todas"));
        return new Mundo(Cliente(actor, a), Cliente(sin, a), a, b);
    }

    private HttpClient Cliente(long usuario, long inst)
    {
        var f = new FabricaApi(pg.CadenaApp).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton<IReloj>(new RelojFijo(Hoy))));
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    private static async Task<JsonElement> Json(HttpClient c, string ruta)
    {
        var r = await c.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Con_reportes_ver_cada_endpoint_responde_200_con_la_forma_esperada()
    {
        var m = await Armar("ok");

        var dot = await Json(m.CA, "/reportes/dotacion");
        Assert.Equal(2, dot.GetProperty("totalActivos").GetInt32());
        Assert.Equal(JsonValueKind.Array, dot.GetProperty("porEstado").ValueKind);
        Assert.Equal(JsonValueKind.Array, dot.GetProperty("porUnidad").ValueKind);
        Assert.Equal(JsonValueKind.Array, dot.GetProperty("porCondicion").ValueKind);

        var vac = await Json(m.CA, "/reportes/vacaciones");
        Assert.True(vac.TryGetProperty("totalDevengado", out _));
        Assert.True(vac.TryGetProperty("totalDisponible", out _));
        Assert.Equal(JsonValueKind.Array, vac.GetProperty("porUnidad").ValueKind);

        var per = await Json(m.CA, "/reportes/permisos?anio=" + Hoy.Year);
        Assert.Equal(4m, per.GetProperty("porTipo").EnumerateArray().Single().GetProperty("cantidad").GetDecimal());
        Assert.Equal(JsonValueKind.Array, per.GetProperty("porEstado").ValueKind);

        var inc = await Json(m.CA, "/reportes/incapacidades?anio=" + Hoy.Year);
        var g = inc.GetProperty("porTipo").EnumerateArray().Single();
        Assert.Equal(3, g.GetProperty("dias").GetInt32());
        Assert.Equal(1, g.GetProperty("cantidad").GetInt32());

        var ate = await Json(m.CA, "/reportes/atestados");
        Assert.Equal(1, ate.GetProperty("totalPendientes").GetInt32());
        Assert.Equal(JsonValueKind.Array, ate.GetProperty("porEstado").ValueKind);
    }

    [Fact]
    public async Task Sin_reportes_ver_los_cinco_endpoints_responden_403()
    {
        var m = await Armar("403");
        foreach (var ruta in Rutas)
            Assert.Equal(HttpStatusCode.Forbidden, (await m.SinPermiso.GetAsync(ruta)).StatusCode);
    }

    [Fact]
    public async Task No_fuga_el_actor_de_A_nunca_ve_los_numeros_de_B()
    {
        var m = await Armar("nf");
        var anio = Hoy.Year;

        // Control positivo: A ve lo suyo y no los 7 activos de B.
        var dot = await Json(m.CA, "/reportes/dotacion");
        Assert.Equal(2, dot.GetProperty("totalActivos").GetInt32());
        Assert.Equal(2, dot.GetProperty("porEstado").EnumerateArray().Sum(x => x.GetProperty("cantidad").GetInt32()));

        var per = await Json(m.CA, $"/reportes/permisos?anio={anio}");
        var tipos = per.GetProperty("porTipo").EnumerateArray().ToList();
        var t = Assert.Single(tipos);
        Assert.Equal("Dias reanf", t.GetProperty("tipo").GetString());
        Assert.Equal(4m, t.GetProperty("cantidad").GetDecimal());
        Assert.DoesNotContain("rebnf", per.GetRawText());

        var inc = await Json(m.CA, $"/reportes/incapacidades?anio={anio}");
        var g = Assert.Single(inc.GetProperty("porTipo").EnumerateArray().ToList());
        Assert.Equal(3, g.GetProperty("dias").GetInt32());
        Assert.DoesNotContain("rebnf", inc.GetRawText());

        var ate = await Json(m.CA, "/reportes/atestados");
        Assert.Equal(1, ate.GetProperty("totalPendientes").GetInt32());
    }

    [Fact]
    public async Task Permisos_sin_anio_usa_el_anio_del_reloj()
    {
        var m = await Armar("anio");
        var sinAnio = await Json(m.CA, "/reportes/permisos");
        var conAnio = await Json(m.CA, "/reportes/permisos?anio=" + Hoy.Year);
        Assert.Equal(conAnio.GetRawText(), sinAnio.GetRawText());
        Assert.Equal(4m, sinAnio.GetProperty("porTipo").EnumerateArray().Single().GetProperty("cantidad").GetDecimal());

        var otro = await Json(m.CA, "/reportes/permisos?anio=" + (Hoy.Year - 1));
        Assert.Empty(otro.GetProperty("porTipo").EnumerateArray());

        var incSin = await Json(m.CA, "/reportes/incapacidades");
        Assert.Equal(3, incSin.GetProperty("porTipo").EnumerateArray().Single().GetProperty("dias").GetInt32());
    }
}
