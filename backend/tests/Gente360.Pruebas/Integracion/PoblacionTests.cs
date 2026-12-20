using System.Net;
using System.Net.Http.Json;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;
using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>RF-SEG-02: control de acceso por poblacion (unidad propia y descendientes).</summary>
public class PoblacionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record PersonaDto(long Id, string Nombre, long? UnidadId);
    private record PaginaDto(List<PersonaDto> Items, int Total);

    private sealed record Mundo(long Inst, long Raiz, long Hijo, long Ajena,
        long PJefe, long PHijo, long PAjena, long PSinUnidad);

    private static async Task<long> NuevaUnidad(DatosTenant d, long inst, string codigo, long? padre)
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

    private static async Task Nombrar(DatosTenant d, long inst, long persona, long? unidad, DateOnly desde, DateOnly? hasta = null)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
            UnidadId = unidad, VigenciaDesde = desde, VigenciaHasta = hasta, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<(DatosTenant D, Mundo M)> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        var raiz = await NuevaUnidad(d, inst, "R", null);
        var hijo = await NuevaUnidad(d, inst, "H", raiz);
        var ajena = await NuevaUnidad(d, inst, "X", null);
        var pJefe = await NuevaPersona(d, inst, "1", raiz);
        var pHijo = await NuevaPersona(d, inst, "2", hijo);
        var pAjena = await NuevaPersona(d, inst, "3", ajena);
        var pSin = await NuevaPersona(d, inst, "4", null);
        await Nombrar(d, inst, pJefe, raiz, new DateOnly(2020, 1, 1));
        return (d, new Mundo(inst, raiz, hijo, ajena, pJefe, pHijo, pAjena, pSin));
    }

    [Fact]
    public async Task Jefe_ve_su_unidad_y_descendientes_y_no_otras()
    {
        var (d, m) = await Armar("pob-jefe");
        var u = await d.UsuarioPoblacion(m.Inst, "jefe@pob-jefe.test", m.PJefe, ("personas", "ver"));
        var c = d.Cliente(u, m.Inst);

        var pagina = (await c.GetFromJsonAsync<PaginaDto>("/personas"))!;

        Assert.Equal(new[] { m.PJefe, m.PHijo }.Order(), pagina.Items.Select(p => p.Id).Order());
        Assert.Equal(2, pagina.Total);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/personas/{m.PHijo}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/personas/{m.PHijo}/expediente")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/personas/{m.PHijo}/linea-tiempo")).StatusCode);
        foreach (var fuera in new[] { m.PAjena, m.PSinUnidad })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{fuera}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{fuera}/expediente")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{fuera}/linea-tiempo")).StatusCode);
        }
    }

    [Fact]
    public async Task Jefe_de_subunidad_no_ve_la_unidad_padre()
    {
        var (d, m) = await Armar("pob-sub");
        await Nombrar(d, m.Inst, m.PHijo, m.Hijo, new DateOnly(2020, 1, 1));
        var u = await d.UsuarioPoblacion(m.Inst, "sub@pob-sub.test", m.PHijo, ("personas", "ver"));
        var c = d.Cliente(u, m.Inst);

        var pagina = (await c.GetFromJsonAsync<PaginaDto>("/personas"))!;

        Assert.Equal([m.PHijo], pagina.Items.Select(p => p.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{m.PJefe}")).StatusCode);
    }

    [Fact]
    public async Task Nombramiento_vencido_no_otorga_alcance()
    {
        var (d, m) = await Armar("pob-venc");
        await using (var db = d.Admin())
            await db.Nombramientos.Where(n => n.PersonaId == m.PJefe)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.VigenciaHasta, new DateOnly(2021, 1, 1)));
        var u = await d.UsuarioPoblacion(m.Inst, "venc@pob-venc.test", m.PJefe, ("personas", "ver"));
        var c = d.Cliente(u, m.Inst);

        Assert.Empty((await c.GetFromJsonAsync<PaginaDto>("/personas"))!.Items);
    }

    [Fact]
    public async Task Admin_de_institucion_ve_todas()
    {
        var (d, m) = await Armar("pob-admin");
        var u = await d.Usuario(m.Inst, "adm@pob-admin.test", admin: true);
        var c = d.Cliente(u, m.Inst);

        var pagina = (await c.GetFromJsonAsync<PaginaDto>("/personas"))!;

        Assert.Equal(4, pagina.Total);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/personas/{m.PAjena}/expediente")).StatusCode);
    }

    [Fact]
    public async Task Sin_persona_ni_alcance_total_falla_cerrado()
    {
        var (d, m) = await Armar("pob-cerrado");
        var u = await d.UsuarioPoblacion(m.Inst, "sin@pob-cerrado.test", null, ("personas", "ver"));
        var c = d.Cliente(u, m.Inst);

        var pagina = (await c.GetFromJsonAsync<PaginaDto>("/personas"))!;

        Assert.Empty(pagina.Items);
        Assert.Equal(0, pagina.Total);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{m.PJefe}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{m.PJefe}/expediente")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{m.PJefe}/linea-tiempo")).StatusCode);
    }

    [Fact]
    public async Task Persona_ligada_sin_nombramiento_vigente_falla_cerrado()
    {
        var (d, m) = await Armar("pob-sinnom");
        var u = await d.UsuarioPoblacion(m.Inst, "sn@pob-sinnom.test", m.PAjena, ("personas", "ver")); // PAjena no tiene nombramiento
        var c = d.Cliente(u, m.Inst);

        Assert.Empty((await c.GetFromJsonAsync<PaginaDto>("/personas"))!.Items);
    }

    [Fact]
    public async Task Con_ver_todas_ve_todo_sin_ser_admin()
    {
        var (d, m) = await Armar("pob-todas");
        var u = await d.UsuarioPoblacion(m.Inst, "gh@pob-todas.test", null, ("personas", "ver"), ("personas", "ver.todas"));
        var c = d.Cliente(u, m.Inst);

        Assert.Equal(4, (await c.GetFromJsonAsync<PaginaDto>("/personas"))!.Total);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/personas/{m.PSinUnidad}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/personas/{m.PAjena}/linea-tiempo")).StatusCode);
    }

    // Sub-recursos por persona: mismo alcance que /expediente (404 fuera de la poblacion visible).
    [Theory]
    [InlineData("nombramientos")]
    [InlineData("nombramientos/vigente")]
    [InlineData("atestados")]
    [InlineData("antiguedad")]
    [InlineData("documentos")]
    public async Task Subrecursos_por_persona_respetan_el_alcance(string ruta)
    {
        var codigo = "pob-sub-" + ruta.Replace("/", "-");
        var (d, m) = await Armar(codigo);
        await Nombrar(d, m.Inst, m.PAjena, m.Ajena, new DateOnly(2020, 1, 1)); // para que "vigente" exista tambien fuera del alcance
        var jefe = d.Cliente(await d.UsuarioPoblacion(m.Inst, $"jefe.test", m.PJefe, ("personas", "ver")), m.Inst);
        var admin = d.Cliente(await d.Usuario(m.Inst, $"adm.test", admin: true), m.Inst);

        Assert.Equal(HttpStatusCode.OK, (await jefe.GetAsync($"/personas/{m.PJefe}/{ruta}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await jefe.GetAsync($"/personas/{m.PAjena}/{ruta}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/personas/{m.PJefe}/{ruta}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/personas/{m.PAjena}/{ruta}")).StatusCode);
    }

    [Fact]
    public async Task Actor_de_otra_institucion_nunca_ve_personas_ajenas()
    {
        var (d, m) = await Armar("pob-fuga-a");
        var otra = await d.Institucion("pob-fuga-b");
        var u = await d.UsuarioPoblacion(otra, "gh@pob-fuga-b.test", null, ("personas", "ver"), ("personas", "ver.todas"));
        var c = d.Cliente(u, otra);

        Assert.Empty((await c.GetFromJsonAsync<PaginaDto>("/personas"))!.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{m.PJefe}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/personas/{m.PJefe}/expediente")).StatusCode);
    }

    [Fact]
    public async Task Revisor_acotado_solo_transiciona_atestados_de_su_poblacion()
    {
        var (d, m) = await Armar("pob-rev");
        async Task<long> Atestado(long persona)
        {
            await using var db = d.Admin();
            var x = new Gente360.Dominio.Expediente.Atestados.Capacitacion
            {
                InstitucionId = m.Inst, PersonaId = persona, Nombre = "Curso", Modalidad = Gente360.Dominio.Expediente.Atestados.ModalidadCapacitacion.Asistencia,
                Horas = 4, FechaInicio = new DateOnly(2024, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Capacitaciones.Add(x);
            await db.SaveChangesAsync();
            return x.Id;
        }
        var dentro = await Atestado(m.PHijo);
        var fuera = await Atestado(m.PAjena);
        var rev = d.Cliente(await d.UsuarioPoblacion(m.Inst, "rev@pob-rev.test", m.PJefe, ("atestados", "verificar")), m.Inst);
        var admin = d.Cliente(await d.Usuario(m.Inst, "adm@pob-rev.test", admin: true), m.Inst);

        Assert.Equal(HttpStatusCode.NotFound, (await rev.PostAprobarAsync($"/personas/{m.PAjena}/atestados/capacitaciones/{fuera}/verificar")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rev.PostAsync($"/personas/{m.PAjena}/atestados/capacitaciones/{fuera}/tomar", null)).StatusCode);
        // id de atestado ajeno bajo una persona dentro de alcance: tambien 404
        Assert.Equal(HttpStatusCode.NotFound, (await rev.PostAprobarAsync($"/personas/{m.PHijo}/atestados/capacitaciones/{fuera}/verificar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAprobarAsync($"/personas/{m.PHijo}/atestados/capacitaciones/{dentro}/verificar")).StatusCode);
        // el alcance total (admin) si llega a la persona ajena
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAprobarAsync($"/personas/{m.PAjena}/atestados/capacitaciones/{fuera}/verificar")).StatusCode);

        // otra institucion: 404
        var otra = await d.Institucion("pob-rev-b");
        var ajeno = d.Cliente(await d.Usuario(otra, "gh@pob-rev-b.test", permisos: [("atestados", "verificar")]), otra);
        Assert.Equal(HttpStatusCode.NotFound, (await ajeno.PostAprobarAsync($"/personas/{m.PHijo}/atestados/capacitaciones/{dentro}/verificar")).StatusCode);
    }
}
