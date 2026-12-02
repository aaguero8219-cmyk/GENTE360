using System.Net;
using System.Net.Http.Json;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;

namespace Gente360.Pruebas.Integracion;

/// <summary>Vista de jefatura (Inc 11): dotacion de plazas acotada a la poblacion propia (unidad + descendientes), solo lectura.</summary>
public class EquipoPlazasTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record DotUnidad(long? UnidadId, string Unidad, int Plazas, int Ocupadas, int Vacantes, int Congeladas);

    private static async Task<long> NuevaUnidad(DatosTenant d, long inst, string codigo, long? padre = null)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo, PadreId = padre };
        db.Unidades.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static async Task<long> NuevaPersona(DatosTenant d, long inst, string numero, long? unidad)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = numero,
            Nombre = "N" + numero, PrimerApellido = "A", UnidadId = unidad, Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task Plaza(DatosTenant d, long inst, string numero, long? unidad, EstadoPlaza estado = EstadoPlaza.Activa)
    {
        await using var db = d.Admin();
        db.Plazas.Add(new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = "C", Jornada = "J", UnidadId = unidad,
            Condicion = Condicion.Propiedad, Estado = estado, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    // TI (con hija TI-SOPORTE) y RH aparte. Plazas: TI x2, TI-SOPORTE x1, RH x3 (una congelada).
    private static async Task<(DatosTenant D, long Inst, long Ti, long Soporte, long Rh, HttpClient Jefe)> Armar(PostgresFixture pg, string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var ti = await NuevaUnidad(d, inst, "TI");
        var soporte = await NuevaUnidad(d, inst, "TI-SOPORTE", ti);
        var rh = await NuevaUnidad(d, inst, "RH");
        var pJefe = await NuevaPersona(d, inst, codigo + "-1", ti);
        await using (var db = d.Admin()) // el alcance sale del nombramiento vigente de la jefatura
        {
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = inst, PersonaId = pJefe, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
                UnidadId = ti, VigenciaDesde = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await Plaza(d, inst, codigo + "-T1", ti);
        await Plaza(d, inst, codigo + "-T2", ti);
        await Plaza(d, inst, codigo + "-S1", soporte);
        await Plaza(d, inst, codigo + "-R1", rh);
        await Plaza(d, inst, codigo + "-R2", rh);
        await Plaza(d, inst, codigo + "-R3", rh, EstadoPlaza.Congelada);
        var jefe = d.Cliente(await d.UsuarioPoblacion(inst, "jefe@" + codigo + ".test", pJefe, ("personas", "ver")), inst);
        return (d, inst, ti, soporte, rh, jefe);
    }

    [Fact]
    public async Task Jefatura_ve_solo_la_dotacion_de_su_poblacion()
    {
        var (_, _, ti, soporte, rh, jefe) = await Armar(pg, "ep-jefe");
        var r = (await jefe.GetFromJsonAsync<List<DotUnidad>>("/equipo/plazas"))!;

        Assert.Equal(2, r.Count); // su unidad y la descendiente; nunca RH
        Assert.DoesNotContain(r, x => x.UnidadId == rh);
        Assert.Equal(2, r.Single(x => x.UnidadId == ti).Plazas);
        Assert.Equal(1, r.Single(x => x.UnidadId == soporte).Plazas);
        Assert.Equal(3, r.Sum(x => x.Plazas));
    }

    [Fact]
    public async Task Sin_poblacion_es_403()
    {
        var (d, inst, _, _, _, _) = await Armar(pg, "ep-vacio");
        var sinEquipo = d.Cliente(await d.UsuarioPoblacion(inst, "x@ep-vacio.test", null, ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinEquipo.GetAsync("/equipo/plazas")).StatusCode);
    }

    [Fact]
    public async Task Admin_ve_toda_la_institucion_y_no_otra()
    {
        var (d, inst, ti, soporte, rh, _) = await Armar(pg, "ep-adm-a");
        await Armar(pg, "ep-adm-b");
        var admin = d.Cliente(await d.Usuario(inst, "adm@ep-adm-a.test", admin: true), inst);
        var r = (await admin.GetFromJsonAsync<List<DotUnidad>>("/equipo/plazas"))!;

        Assert.Equal(3, r.Count);
        Assert.Equal(6, r.Sum(x => x.Plazas));
        Assert.Equal(1, r.Single(x => x.UnidadId == rh).Congeladas);
        Assert.All(r, x => Assert.Contains(x.UnidadId, new long?[] { ti, soporte, rh }));
    }
}
