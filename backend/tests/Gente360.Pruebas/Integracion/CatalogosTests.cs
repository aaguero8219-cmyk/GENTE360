using System.Net;
using System.Net.Http.Json;
using UnidadEntidad = Gente360.Dominio.Catalogos.Unidad;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

/// <summary>Siembra de apoyo con el contexto ADMIN (superusuario, sin RLS).</summary>
public sealed class DatosTenant(PostgresFixture pg)
{
    /// <summary>Clave real de todo usuario sembrado sin clave propia: el step-up de las aprobaciones la exige (ver StepUpHttp).</summary>
    private static readonly Lazy<string> HashClaveAprobacion = new(() => Gente360.Infraestructura.Seguridad.HashContrasena.Hash(StepUpHttp.Clave));

    public Gente360DbContext Admin() =>
        new(new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(pg.CadenaAdmin).Options);

    public async Task<long> Institucion(string codigo)
    {
        await using var db = Admin();
        var i = await db.Instituciones.FirstOrDefaultAsync(x => x.Codigo == codigo);
        if (i is null)
        {
            i = new Institucion { Codigo = codigo, Nombre = codigo, Tipo = TipoInstitucion.Publico, PaqueteNormativo = "x" };
            db.Instituciones.Add(i);
            await db.SaveChangesAsync();
        }
        return i.Id;
    }

    /// <summary>
    /// Crea un usuario con un rol (admin o con permisos concretos). Devuelve su id. Si tiene personas.ver recibe tambien
    /// personas.ver.todas (alcance total): las pruebas heredadas no son de poblacion; para eso esta UsuarioPoblacion.
    /// </summary>
    public async Task<long> Usuario(long institucionId, string correo, bool admin = false, params (string Recurso, string Accion)[] permisos)
    {
        if (permisos.Contains(("personas", "ver")) && !permisos.Contains(("personas", "ver.todas")))
            permisos = [.. permisos, ("personas", "ver.todas")];
        return await CrearUsuario(institucionId, correo, null, admin, permisos);
    }

    /// <summary>Como Usuario pero SIN alcance total implicito y ligado (opcional) a una persona.</summary>
    public Task<long> UsuarioPoblacion(long institucionId, string correo, long? personaId, params (string Recurso, string Accion)[] permisos) =>
        CrearUsuario(institucionId, correo, personaId, false, permisos);

    /// <summary>Como UsuarioPoblacion pero con clave real y, opcional, secreto TOTP (cifrado con el protector de la fabrica bajo prueba; MFA habilitado).</summary>
    public Task<long> UsuarioConCredenciales(long institucionId, string correo, long? personaId, string clave, string? totpSecretoBase32 = null,
        Gente360.Infraestructura.Seguridad.IProtectorSecretos? protector = null, params (string Recurso, string Accion)[] permisos) =>
        CrearUsuario(institucionId, correo, personaId, false, permisos, clave, totpSecretoBase32, protector);

    private async Task<long> CrearUsuario(long institucionId, string correo, long? personaId, bool admin, (string Recurso, string Accion)[] permisos,
        string? clave = null, string? totpSecretoBase32 = null, Gente360.Infraestructura.Seguridad.IProtectorSecretos? protector = null)
    {
        await using var db = Admin();
        var rol = new Rol { InstitucionId = institucionId, Nombre = "r-" + Guid.NewGuid().ToString("N"), EsAdmin = admin };
        db.Roles.Add(rol);
        var u = new Usuario { InstitucionId = institucionId, Correo = correo, Nombre = correo, ContrasenaHash = clave is null ? HashClaveAprobacion.Value : Gente360.Infraestructura.Seguridad.HashContrasena.Hash(clave), PersonaId = personaId };
        if (totpSecretoBase32 is not null)
        {
            u.TotpSecret = protector!.Cifrar(totpSecretoBase32);
            u.MfaHabilitado = true;
        }
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = rol.Id, InstitucionId = institucionId });
        foreach (var (recurso, accion) in permisos)
        {
            var p = await db.Permisos.SingleAsync(x => x.Recurso == recurso && x.Accion == accion);
            db.RolPermisos.Add(new RolPermiso { RolId = rol.Id, PermisoId = p.Id, InstitucionId = institucionId });
        }
        await db.SaveChangesAsync();
        return u.Id;
    }

    /// <summary>
    /// Persona custodia vigente de planilla (fila en custodio_acceso). Su rol lleva solo los permisos dados: para ser apta
    /// no debe ser admin ni tener roles.editar/usuarios.editar. La designacion real llega con la activacion del modulo.
    /// </summary>
    public async Task<long> Custodio(long institucionId, string correo, params (string Recurso, string Accion)[] permisos)
    {
        var id = await CrearUsuario(institucionId, correo, null, false, permisos);
        await using var db = Admin();
        db.CustodiosAcceso.Add(new CustodioAcceso
        {
            InstitucionId = institucionId, UsuarioId = id, Recurso = RecursosReservados.Planilla,
            DesignadoPor = 0, DesignadoEn = DateTimeOffset.UtcNow, // 0 = designacion sembrada por la prueba (sin FK)
        });
        await db.SaveChangesAsync();
        return id;
    }

    /// <summary>
    /// Usuario con un rol que lleva planilla.{acciones} Y la confirmacion vigente de cada accion, hecha por una persona
    /// custodia sembrada aparte (respeta el CHECK de no autoconfirmacion). Devuelve el id del usuario.
    /// </summary>
    public async Task<long> UsuarioPlanilla(long institucionId, string correo, params string[] acciones)
    {
        var id = await CrearUsuario(institucionId, correo, null, false,
            [.. acciones.Select(a => (RecursosReservados.Planilla, a))]);
        var custodio = await Custodio(institucionId, "custodio-" + Guid.NewGuid().ToString("N")[..12] + "@semilla.test");
        await using var db = Admin();
        foreach (var accion in acciones)
            db.AccesosReservados.Add(new AccesoReservado
            {
                InstitucionId = institucionId, UsuarioId = id, Recurso = RecursosReservados.Planilla, Accion = accion,
                Estado = EstadoAccesoReservado.Confirmado, ConfirmadoPor = custodio, ConfirmadoEn = DateTimeOffset.UtcNow,
            });
        await db.SaveChangesAsync();
        return id;
    }

    public HttpClient Cliente(long usuarioId, long institucionId)
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuarioId.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", institucionId.ToString());
        return c;
    }
}

public class CatalogosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private record UnidadDto(long Id, string Codigo, string Nombre, long? PadreId);
    private record Alta(string Codigo, string Nombre, long? PadreId);

    private static async Task<long> CrearUnidad(HttpClient c, string codigo, long? padre = null)
    {
        var r = await c.PostAsJsonAsync("/catalogos/unidades", new Alta(codigo, "Unidad " + codigo, padre));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<UnidadDto>())!.Id;
    }

    [Fact]
    public async Task Unidad_jerarquica_lista_descendientes()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cat-jer");
        var u = await datos.Usuario(inst, "ed@jer.test", permisos: ("catalogos", "editar"));
        var c = datos.Cliente(u, inst);

        var raiz = await CrearUnidad(c, "R");
        var hijo = await CrearUnidad(c, "H", raiz);
        var nieto = await CrearUnidad(c, "N", hijo);
        var otraRaiz = await CrearUnidad(c, "R2");
        var hermano = await CrearUnidad(c, "H2", otraRaiz);

        var desc = await c.GetFromJsonAsync<List<UnidadDto>>($"/catalogos/unidades/{raiz}/descendientes");

        Assert.Equal(new[] { hijo, nieto }.Order(), desc!.Select(d => d.Id).Order());
        Assert.DoesNotContain(desc, d => d.Id == hermano || d.Id == raiz);
    }

    [Fact]
    public void Unidad_Descendientes_recorre_el_arbol_sin_ciclarse()
    {
        var a = new UnidadEntidad { Id = 1, Nombre = "a" };
        var b = new UnidadEntidad { Id = 2, Nombre = "b", PadreId = 1 };
        var c = new UnidadEntidad { Id = 3, Nombre = "c", PadreId = 2 };
        a.Hijos.Add(b); b.Hijos.Add(c); c.Hijos.Add(a); // ciclo corrupto: no debe colgarse

        Assert.Equal(new long[] { 2, 3 }.Order(), a.Descendientes().Select(x => x.Id).Order());
    }

    [Fact]
    public async Task Unidad_no_puede_ser_su_propio_ancestro()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cat-ciclo");
        var u = await datos.Usuario(inst, "ed@ciclo.test", permisos: ("catalogos", "editar"));
        var c = datos.Cliente(u, inst);
        var raiz = await CrearUnidad(c, "R");
        var hijo = await CrearUnidad(c, "H", raiz);

        var r = await c.PutAsJsonAsync($"/catalogos/unidades/{raiz}", new Alta("R", "R", hijo));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Catalogo_requiere_permiso()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cat-permiso");
        var sin = await datos.Usuario(inst, "sin@permiso.test", permisos: ("personas", "ver"));
        var con = await datos.Usuario(inst, "con@permiso.test", permisos: ("catalogos", "editar"));

        var denegado = await datos.Cliente(sin, inst)
            .PostAsJsonAsync("/catalogos/clases-puesto", new { codigo = "P1", nombre = "Profesional 1" });
        var permitido = await datos.Cliente(con, inst)
            .PostAsJsonAsync("/catalogos/clases-puesto", new { codigo = "P1", nombre = "Profesional 1" });

        Assert.Equal(HttpStatusCode.Forbidden, denegado.StatusCode);
        Assert.Equal(HttpStatusCode.Created, permitido.StatusCode);
    }

    [Fact]
    public async Task Catalogo_por_institucion_no_se_ve_entre_instituciones()
    {
        var datos = new DatosTenant(pg);
        var a = await datos.Institucion("cat-a");
        var b = await datos.Institucion("cat-b");
        var ua = await datos.Usuario(a, "ed@a.test", permisos: ("catalogos", "editar"));
        var ub = await datos.Usuario(b, "ed@b.test", permisos: ("catalogos", "editar"));
        var ca = datos.Cliente(ua, a);
        var cb = datos.Cliente(ub, b);
        var idA = await CrearUnidad(ca, "SOLO-A");

        var listaB = await cb.GetFromJsonAsync<List<UnidadDto>>("/catalogos/unidades");
        var directo = await cb.GetAsync($"/catalogos/unidades/{idA}");
        var hijoCruzado = await cb.PostAsJsonAsync("/catalogos/unidades", new Alta("X", "X", idA));

        Assert.DoesNotContain(listaB!, x => x.Id == idA);
        Assert.Equal(HttpStatusCode.NotFound, directo.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, hijoCruzado.StatusCode);
    }

    [Fact]
    public async Task Catalogos_globales_son_de_solo_lectura_para_la_app()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cat-glob");
        var u = await datos.Usuario(inst, "ed@glob.test", admin: true);
        var c = datos.Cliente(u, inst);

        var paises = await c.GetFromJsonAsync<List<System.Text.Json.JsonElement>>("/catalogos/paises");
        var escribir = await c.PostAsJsonAsync("/catalogos/paises", new { codigo = "ZZ", nombre = "Zz" });

        Assert.Contains(paises!, p => p.GetProperty("codigo").GetString() == "CR");
        Assert.True(escribir.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
    }

    [Theory]
    [InlineData("INSERT INTO pais (codigo, nombre) VALUES ('ZZ','Zz')")]
    [InlineData("INSERT INTO nivel_academico (nombre, orden) VALUES ('Zz', 99)")]
    [InlineData("INSERT INTO institucion_educativa (nombre, pais_codigo) VALUES ('Zz','CR')")]
    [InlineData("UPDATE pais SET nombre = 'x'")]
    [InlineData("DELETE FROM nivel_academico")]
    public async Task Catalogos_globales_la_BD_niega_escritura_al_rol_de_la_app(string sql)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);

        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());

        Assert.Equal("42501", ex.SqlState);
    }

    [Fact]
    public async Task Unidad_con_hijos_activos_no_se_desactiva()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cat-baja");
        var c = datos.Cliente(await datos.Usuario(inst, "ed@baja.test", permisos: ("catalogos", "editar")), inst);
        var raiz = await CrearUnidad(c, "R");
        var hijo = await CrearUnidad(c, "H", raiz);

        Assert.Equal(HttpStatusCode.Conflict, (await c.DeleteAsync($"/catalogos/unidades/{raiz}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await c.PutAsJsonAsync($"/catalogos/unidades/{raiz}", new { codigo = "R", nombre = "R", activo = false })).StatusCode);

        // Una vez inactivo el hijo, el padre ya puede darse de baja.
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/catalogos/unidades/{hijo}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/catalogos/unidades/{raiz}")).StatusCode);
    }

    [Fact]
    public async Task Unidad_no_se_reparenta_ni_se_crea_bajo_una_unidad_inactiva()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cat-inactiva");
        var c = datos.Cliente(await datos.Usuario(inst, "ed@inactiva.test", permisos: ("catalogos", "editar")), inst);
        var inactiva = await CrearUnidad(c, "I");
        var otra = await CrearUnidad(c, "O");
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/catalogos/unidades/{inactiva}")).StatusCode);

        var reparentar = await c.PutAsJsonAsync($"/catalogos/unidades/{otra}", new Alta("O", "O", inactiva));
        var crear = await c.PostAsJsonAsync("/catalogos/unidades", new Alta("X", "X", inactiva));

        Assert.Equal(HttpStatusCode.BadRequest, reparentar.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, crear.StatusCode);
    }

    [Fact]
    public async Task Editar_unidad_no_borra_su_jefatura()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cat-jef-put");
        var c = datos.Cliente(await datos.Usuario(inst, "ed@jefput.test", permisos: ("catalogos", "editar")), inst);
        var id = await CrearUnidad(c, "J");
        long persona;
        await using (var db = datos.Admin())
        {
            var p = new Gente360.Dominio.Expediente.Persona
            {
                InstitucionId = inst, TipoIdentificacion = Gente360.Dominio.Expediente.TipoIdentificacion.Cedula, NumeroIdentificacion = "1-1111-1111",
                Nombre = "N", PrimerApellido = "A", Estado = Gente360.Dominio.Expediente.EstadoPersona.Activo,
                FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Personas.Add(p);
            await db.SaveChangesAsync();
            persona = p.Id;
            (await db.Unidades.SingleAsync(x => x.Id == id)).JefaturaPersonaId = persona;
            await db.SaveChangesAsync();
        }

        var r = await c.PutAsJsonAsync($"/catalogos/unidades/{id}", new Alta("J", "Nuevo nombre", null));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        await using var db2 = datos.Admin();
        var u = await db2.Unidades.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal("Nuevo nombre", u.Nombre);
        Assert.Equal(persona, u.JefaturaPersonaId);
    }

    [Fact]
    public async Task Unidad_acepta_tipo_y_nivel_y_rechaza_tipo_inexistente()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cat-tipo-niv");
        var c = datos.Cliente(await datos.Usuario(inst, "ed@tipoy.test", permisos: ("catalogos", "editar")), inst);
        long tipo;
        await using (var db = datos.Admin())
        {
            var t = new Gente360.Dominio.Organigrama.TipoUnidad { InstitucionId = inst, Codigo = "DEP", Nombre = "Departamento", NivelDefault = 3 };
            db.TiposUnidad.Add(t);
            await db.SaveChangesAsync();
            tipo = t.Id;
        }

        var alta = await c.PostAsJsonAsync("/catalogos/unidades", new { codigo = "T1", nombre = "T1", tipoUnidadId = tipo, nivelJerarquico = 3 });
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
        var id = (await alta.Content.ReadFromJsonAsync<UnidadDto>())!.Id;
        await using (var db = datos.Admin())
        {
            var u = await db.Unidades.AsNoTracking().SingleAsync(x => x.Id == id);
            Assert.Equal(tipo, u.TipoUnidadId);
            Assert.Equal(3, u.NivelJerarquico);
        }

        var put = await c.PutAsJsonAsync($"/catalogos/unidades/{id}", new { codigo = "T1", nombre = "T1", tipoUnidadId = tipo, nivelJerarquico = 5 });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        await using (var db = datos.Admin())
            Assert.Equal(5, (await db.Unidades.AsNoTracking().SingleAsync(x => x.Id == id)).NivelJerarquico);

        var malPut = await c.PutAsJsonAsync($"/catalogos/unidades/{id}", new { codigo = "T1", nombre = "T1", tipoUnidadId = 999999 });
        var malAlta = await c.PostAsJsonAsync("/catalogos/unidades", new { codigo = "T2", nombre = "T2", tipoUnidadId = 999999 });
        Assert.Equal(HttpStatusCode.BadRequest, malPut.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, malAlta.StatusCode);
    }

    [Fact]
    public async Task Unidad_rechaza_tipo_inactivo_y_put_reemplaza_el_nivel()
    {
        var datos = new DatosTenant(pg);
        var inst = await datos.Institucion("cat-tipo-inact");
        var c = datos.Cliente(await datos.Usuario(inst, "ed@tinact.test", permisos: ("catalogos", "editar")), inst);
        long tipo;
        await using (var db = datos.Admin())
        {
            var t = new Gente360.Dominio.Organigrama.TipoUnidad { InstitucionId = inst, Codigo = "OLD", Nombre = "Viejo", NivelDefault = 2, Activo = false };
            db.TiposUnidad.Add(t);
            await db.SaveChangesAsync();
            tipo = t.Id;
        }
        var alta = await c.PostAsJsonAsync("/catalogos/unidades", new { codigo = "I1", nombre = "I1", tipoUnidadId = tipo });
        Assert.Equal(HttpStatusCode.BadRequest, alta.StatusCode);

        var ok = await c.PostAsJsonAsync("/catalogos/unidades", new { codigo = "I2", nombre = "I2", nivelJerarquico = 4 });
        var id = (await ok.Content.ReadFromJsonAsync<UnidadDto>())!.Id;
        var put = await c.PutAsJsonAsync($"/catalogos/unidades/{id}", new { codigo = "I2", nombre = "I2", tipoUnidadId = tipo });
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);

        var put2 = await c.PutAsJsonAsync($"/catalogos/unidades/{id}", new { codigo = "I2", nombre = "I2" });
        Assert.Equal(HttpStatusCode.OK, put2.StatusCode);
        await using var db2 = datos.Admin();
        Assert.Equal(0, (await db2.Unidades.AsNoTracking().SingleAsync(x => x.Id == id)).NivelJerarquico);
    }
}
