using System.Net;
using System.Net.Http.Json;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;
using Gente360.Dominio.Expediente;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Pruebas.Integracion;

/// <summary>Condicion de discapacidad (Ley 7600): dato confidencial, protegido por permiso propio + alcance de poblacion.</summary>
public class DiscapacidadTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record CondicionDto(bool TieneDiscapacidad, string? Tipo, string? Descripcion, string? AjustesRazonables, string Confidencialidad);

    private static async Task<long> NuevaUnidad(DatosTenant d, long inst, string codigo)
    {
        await using var db = d.Admin();
        var u = new UnidadEntidad { InstitucionId = inst, Codigo = codigo, Nombre = codigo };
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

    private static async Task Nombrar(DatosTenant d, long inst, long persona, long? unidad)
    {
        await using var db = d.Admin();
        db.Nombramientos.Add(new Nombramiento
        {
            InstitucionId = inst, PersonaId = persona, Puesto = "P", Clase = "C", Jornada = "J", Condicion = Condicion.Propiedad,
            UnidadId = unidad, VigenciaDesde = new DateOnly(2020, 1, 1), VigenciaHasta = null, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static object Cuerpo(string tipo = "visual") => new
    {
        tieneDiscapacidad = true, tipo, descripcion = "Baja vision", ajustesRazonables = "Pantalla de alto contraste",
    };

    [Fact]
    public async Task Gestionar_guarda_y_ver_lee()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("disc-ok");
        var unidad = await NuevaUnidad(d, inst, "U1");
        var persona = await NuevaPersona(d, inst, "10", unidad);
        var gestor = d.Cliente(await d.Usuario(inst, "g@disc-ok.test", false, ("personas", "ver"), ("discapacidad", "gestionar")), inst);
        var lector = d.Cliente(await d.Usuario(inst, "l@disc-ok.test", false, ("personas", "ver"), ("discapacidad", "ver")), inst);

        Assert.Equal(HttpStatusCode.NotFound, (await lector.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await gestor.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);
        // el gestor sin discapacidad.ver no la lee (permisos separados)
        Assert.Equal(HttpStatusCode.Forbidden, (await gestor.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
        var dto = (await lector.GetFromJsonAsync<CondicionDto>($"/personas/{persona}/discapacidad"))!;
        Assert.True(dto.TieneDiscapacidad);
        Assert.Equal("visual", dto.Tipo);
        Assert.Equal("confidencial", dto.Confidencialidad);

        // upsert: segunda escritura actualiza la unica fila
        Assert.Equal(HttpStatusCode.NoContent, (await gestor.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo("auditiva"))).StatusCode);
        Assert.Equal("auditiva", (await lector.GetFromJsonAsync<CondicionDto>($"/personas/{persona}/discapacidad"))!.Tipo);
        await using var db = d.Admin();
        Assert.Equal(1, await db.CondicionesDiscapacidad.CountAsync(x => x.PersonaId == persona));
        Assert.Equal(2, await db.Bitacora.CountAsync(b => b.Accion == "discapacidad_actualizada" && b.EntidadId == persona.ToString()));
        var filas = await db.Bitacora.Where(b => b.Accion == "discapacidad_actualizada" && b.EntidadId == persona.ToString()).ToListAsync();
        foreach (var b in filas)
        {
            Assert.Null(b.ValorAnterior);
            Assert.Null(b.ValorNuevo);
        }
    }

    [Fact]
    public async Task Sin_permiso_no_ve()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("disc-sinperm");
        var unidad = await NuevaUnidad(d, inst, "U1");
        var persona = await NuevaPersona(d, inst, "20", unidad);
        var gestor = d.Cliente(await d.Usuario(inst, "g@disc-sp.test", false, ("personas", "ver"), ("discapacidad", "gestionar")), inst);
        Assert.Equal(HttpStatusCode.NoContent, (await gestor.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);

        var soloPersonas = d.Cliente(await d.Usuario(inst, "p@disc-sp.test", false, ("personas", "ver")), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloPersonas.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloPersonas.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);
    }

    [Fact]
    public async Task Dueno_ve_la_suya()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("disc-dueno");
        var unidad = await NuevaUnidad(d, inst, "U1");
        var persona = await NuevaPersona(d, inst, "30", unidad);
        var otra = await NuevaPersona(d, inst, "31", unidad);
        var gestor = d.Cliente(await d.Usuario(inst, "g@disc-d.test", false, ("personas", "ver"), ("discapacidad", "gestionar")), inst);
        Assert.Equal(HttpStatusCode.NoContent, (await gestor.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);

        var dueno = d.Cliente(await d.UsuarioPoblacion(inst, "d@disc-d.test", persona), inst);
        var dto = (await dueno.GetFromJsonAsync<CondicionDto>("/me/discapacidad"))!;
        Assert.True(dto.TieneDiscapacidad);
        Assert.Equal("visual", dto.Tipo);
        // el dueno no puede editarla ni leerla por la ruta de RH
        Assert.Equal(HttpStatusCode.Forbidden, (await dueno.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dueno.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await dueno.PutAsJsonAsync("/me/discapacidad", Cuerpo())).StatusCode);

        // otra persona sin registro: 404 en /me
        var sinRegistro = d.Cliente(await d.UsuarioPoblacion(inst, "s@disc-d.test", otra), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await sinRegistro.GetAsync("/me/discapacidad")).StatusCode);
    }

    [Fact]
    public async Task Tipo_invalido_422()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("disc-tipo");
        var unidad = await NuevaUnidad(d, inst, "U1");
        var persona = await NuevaPersona(d, inst, "40", unidad);
        var gestor = d.Cliente(await d.Usuario(inst, "g@disc-t.test", false, ("personas", "ver"), ("discapacidad", "gestionar")), inst);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await gestor.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo("inventado"))).StatusCode);
        await using var db = d.Admin();
        Assert.False(await db.CondicionesDiscapacidad.AnyAsync(x => x.PersonaId == persona));
    }

    [Fact]
    public async Task Fuera_de_alcance_404()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("disc-alcance");
        var propia = await NuevaUnidad(d, inst, "UP");
        var ajena = await NuevaUnidad(d, inst, "UA");
        var jefe = await NuevaPersona(d, inst, "50", propia);
        await Nombrar(d, inst, jefe, propia);
        var persona = await NuevaPersona(d, inst, "51", ajena);
        var admin = d.Cliente(await d.Usuario(inst, "a@disc-al.test", true), inst);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);

        var acotado = d.Cliente(await d.UsuarioPoblacion(inst, "j@disc-al.test", jefe,
            ("personas", "ver"), ("discapacidad", "ver"), ("discapacidad", "gestionar")), inst);
        Assert.Equal(HttpStatusCode.NotFound, (await acotado.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await acotado.PutAsJsonAsync($"/personas/{persona}/discapacidad", Cuerpo())).StatusCode);

        // otra institucion: la persona ni existe para el actor
        var instB = await d.Institucion("disc-alcance-b");
        var otraInst = d.Cliente(await d.Usuario(instB, "a@disc-alb.test", true), instB);
        Assert.Equal(HttpStatusCode.NotFound, (await otraInst.GetAsync($"/personas/{persona}/discapacidad")).StatusCode);
    }
}
