using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Integracion;

public class AtestadosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static object Cap(decimal horas = 8, string inicio = "2024-03-01", string? fin = "2024-03-05", string modalidad = "Aprovechamiento") => new
    {
        nombre = "Seguridad de la informaci\u00f3n", entidadOrganizadora = "INA", modalidad, horas, fechaInicio = inicio, fechaFin = fin,
        areaTematica = "Seguridad", financiamientoInstitucional = true, certificado = "CERT-1",
    };

    private async Task<(long Nivel, long Institucion, long Pais)> Catalogos()
    {
        await using var db = new DatosTenant(pg).Admin();
        return (await db.NivelesAcademicos.Select(x => x.Id).FirstAsync(), await db.InstitucionesEducativas.Select(x => x.Id).FirstAsync(),
            await db.Paises.Select(x => x.Id).FirstAsync());
    }

    private async Task<object> Grado(long? nivel = null, long? inst = null, long? pais = null)
    {
        var c = await Catalogos();
        return new
        {
            nivelAcademicoId = nivel ?? c.Nivel, institucionEducativaId = inst ?? c.Institucion, paisId = pais ?? c.Pais,
            carrera = "Inform\u00e1tica", enfasis = "Redes", titulo = "Licenciatura en Inform\u00e1tica", fechaObtencion = "2015-12-01",
            numeroTituloRegistro = "REG-123", reconocimientoEquiparacion = "RE-9", incorporacionColegio = "CPIC", tipoCategoria = "Profesional",
        };
    }

    private static object Experiencia(string tipo = "Profesional") => new
    {
        empleador = "ICE", puesto = "Analista", tipo, interna = false, sectorPublico = true, fechaInicio = "2010-01-01",
        fechaFin = "2014-01-01", descripcion = "Desarrollo", constancia = "CONST-1",
    };

    [Theory]
    [InlineData("grados")]
    [InlineData("certificaciones")]
    [InlineData("capacitaciones")]
    [InlineData("experiencias")]
    [InlineData("idiomas")]
    public async Task Atestado_nace_pendiente(string tipo)
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "ate-" + tipo[..4]);
        object cuerpo = tipo switch
        {
            "grados" => await Grado(),
            "certificaciones" => new { nombre = "CISSP", entidadEmisora = "ISC2", fechaEmision = "2022-01-01", fechaVencimiento = "2025-01-01", enlaceVerificacionEmisor = "https://isc2.example/v/1" },
            "capacitaciones" => Cap(),
            "experiencias" => Experiencia(),
            _ => new { nombre = "Ingl\u00e9s", nivel = "B2", colegio = "Colegio de Traductores", numeroCarne = "T-1", estadoColegiatura = "Activo", fechaVencimientoColegiatura = "2030-01-01" },
        };
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/{tipo}", cuerpo);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("Pendiente", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estadoVerificacion").GetString());

        var lista = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/atestados");
        var fila = lista.GetProperty(tipo).EnumerateArray().Single();
        Assert.Equal("Pendiente", fila.GetProperty("estadoVerificacion").GetString());
    }

    [Fact]
    public async Task Atestado_registra_creador_y_deja_la_verificacion_vacia()
    {
        var (datos, _, c, p) = await NombramientosTests.Entorno(pg, "ate-audi");
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap());
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        await using var db = datos.Admin();
        var usuario = await db.Usuarios.Where(u => u.Correo == "rh@ate-audi.test").Select(u => u.Id).SingleAsync();
        var cap = await db.Capacitaciones.SingleAsync(x => x.Id == id);
        Assert.Equal(usuario, cap.CreadoPor);
        Assert.Null(cap.EnRevisionPor);
        Assert.Null(cap.VerificadoPor);
        Assert.Null(cap.FechaVerificacion);
        Assert.Null(cap.Observacion);
        Assert.Equal(Gente360.Dominio.Expediente.Atestados.EstadoVerificacion.Pendiente, cap.EstadoVerificacion);

        var fila = (await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/atestados")).GetProperty("capacitaciones").EnumerateArray().Single();
        Assert.Equal(usuario, fila.GetProperty("creadoPor").GetInt64());
        Assert.Equal(JsonValueKind.Null, fila.GetProperty("verificadoPor").ValueKind);
        Assert.Equal(JsonValueKind.Null, fila.GetProperty("observacion").ValueKind);
    }
    [Fact]
    public async Task Capacitacion_rechaza_fecha_fin_anterior_a_inicio()
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "ate-fec");
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap(8, "2024-03-05", "2024-03-01"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("anterior", await r.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    [InlineData(1.55)]
    public async Task Capacitacion_horas_debe_ser_positiva(double horas)
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "ate-hor" + (int)(horas * 100));
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap((decimal)horas));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        // horas ausentes tambien es invalido
        var sin = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", new { nombre = "X", modalidad = "Asistencia", fechaInicio = "2024-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, sin.StatusCode);
        // un decimal esta bien
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap(1.5m))).StatusCode);
    }

    [Fact]
    public async Task El_alta_no_acepta_estado_y_verificar_exige_permiso_de_verificador()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "ate-ver");
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap());
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        // "verificar" sigue sin ser un tipo valido de alta
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAprobarJsonAsync($"/personas/{p}/atestados/verificar", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/personas/{p}/atestados/desconocido", new { })).StatusCode);
        // la ruta de verificacion existe pero exige atestados.verificar (el creador solo tiene personas.editar)
        var v = await c.PostAprobarJsonAsync($"/personas/{p}/atestados/capacitaciones/{id}/verificar", new { });
        Assert.Equal(HttpStatusCode.Forbidden, v.StatusCode);
        var ver = datos.Cliente(await datos.Usuario(inst, "ver@ate-ver.test", permisos: [("personas", "ver")]), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await ver.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones/{id}/tomar", new { })).StatusCode);

        // un cuerpo con estadoVerificacion se ignora: el atestado queda Pendiente
        var intento = await c.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "Franc\u00e9s", nivel = "A1", estadoVerificacion = "Verificado" });
        Assert.Equal(HttpStatusCode.Created, intento.StatusCode);
        Assert.Equal("Pendiente", (await intento.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estadoVerificacion").GetString());
        var lista = await c.GetFromJsonAsync<JsonElement>($"/personas/{p}/atestados");
        Assert.All(lista.GetProperty("idiomas").EnumerateArray(), f => Assert.Equal("Pendiente", f.GetProperty("estadoVerificacion").GetString()));
    }

    [Fact]
    public async Task Grado_exige_obligatorios_y_valida_catalogos()
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "ate-gra");
        var url = $"/personas/{p}/atestados/grados";
        var cat = await Catalogos();
        // faltan obligatorios (HU-EXP-02)
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, new { titulo = "T" })).StatusCode);
        // sin numero de titulo
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, new
        {
            nivelAcademicoId = cat.Nivel, institucionEducativaId = cat.Institucion, carrera = "C", titulo = "T", fechaObtencion = "2020-01-01",
        })).StatusCode);
        // ids de catalogo inexistentes
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, await Grado(nivel: 999999))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, await Grado(inst: 999999))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(url, await Grado(pais: 999999))).StatusCode);
        // la base tambien lo impide (FK a catalogo global)
        await using var db = new DatosTenant(pg).Admin();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO grado_academico (institucion_id, persona_id, estado_verificacion, fecha_creacion, nivel_academico_id, institucion_educativa_id, carrera, titulo, fecha_obtencion, numero_titulo_registro) " +
            $"SELECT institucion_id, id, 'Pendiente', now(), 999999, 999999, 'C', 'T', '2020-01-01', 'N' FROM persona WHERE id = {p}"));
        Assert.Contains("23503", ex.ToString());
        // el caso valido (sin pais) se acepta
        var ok = await Grado();
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync(url, ok)).StatusCode);
    }

    [Fact]
    public async Task Enums_rechazan_numericos_e_indefinidos_y_modalidad_es_impartido()
    {
        var (_, _, c, p) = await NombramientosTests.Entorno(pg, "ate-enu");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "X", nivel = "1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap(modalidad: "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap(modalidad: "Impartida"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap(modalidad: "Impartido"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/atestados/experiencias", Experiencia("2"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/atestados/experiencias", Experiencia("Otra"))).StatusCode);
    }

    [Fact]
    public async Task Atestados_exigen_permisos_y_aislan_instituciones()
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, "ate-aut");
        await c.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "Franc\u00e9s", nivel = "A2" });

        var lector = datos.Cliente(await datos.Usuario(inst, "lee@ate-aut.test", permisos: [("personas", "ver")]), inst);
        Assert.Equal(HttpStatusCode.OK, (await lector.GetAsync($"/personas/{p}/atestados")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "X", nivel = "A1" })).StatusCode);

        var (_, _, otro, _) = await NombramientosTests.Entorno(pg, "ate-otr");
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"/personas/{p}/atestados")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "X", nivel = "A1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync($"/personas/{p}/atestados/idiomas", new { nombre = "X", nivel = "Z9" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/personas/{p}/atestados/otros", new { })).StatusCode);
    }

    [Fact]
    public async Task Rls_directa_aisla_atestados_por_institucion()
    {
        var (_, instA, cA, pA) = await NombramientosTests.Entorno(pg, "ate-rla");
        var (_, instB, _, _) = await NombramientosTests.Entorno(pg, "ate-rlb");
        Assert.Equal(HttpStatusCode.Created, (await cA.PostAsJsonAsync($"/personas/{pA}/atestados/idiomas", new { nombre = "Alem\u00e1n", nivel = "C1" })).StatusCode);

        async Task<long> Contar(long institucion)
        {
            await using var cn = new NpgsqlConnection(pg.CadenaApp);
            await cn.OpenAsync();
            await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
            {
                set.Parameters.AddWithValue("i", institucion.ToString());
                await set.ExecuteScalarAsync();
            }
            await using var q = new NpgsqlCommand("SELECT count(*) FROM idioma WHERE persona_id = @p", cn);
            q.Parameters.AddWithValue("p", pA);
            var n = (long)(await q.ExecuteScalarAsync())!;
            await using var reset = new NpgsqlCommand("SELECT set_config('app.institucion_id', '', false)", cn);
            await reset.ExecuteScalarAsync();
            return n;
        }

        Assert.Equal(1, await Contar(instA));
        Assert.Equal(0, await Contar(instB));
    }

    private async Task<(DatosTenant Datos, long Inst, HttpClient Creador, HttpClient Revisor, long Persona, long Id)> EntornoRevision(string codigo)
    {
        var (datos, inst, c, p) = await NombramientosTests.Entorno(pg, codigo);
        var r = await c.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap());
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var rev = datos.Cliente(await datos.Usuario(inst, $"rev@{codigo}.test", permisos: [("atestados", "verificar"), ("personas", "ver.todas")]), inst);
        return (datos, inst, c, rev, p, id);
    }

    private static string Url(long p, long id, string accion) => $"/personas/{p}/atestados/capacitaciones/{id}/{accion}";

    private static async Task<(string Estado, string? Obs)> Estado(DatosTenant datos, long id)
    {
        await using var db = datos.Admin();
        var x = await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id);
        return (x.EstadoVerificacion.ToString(), x.Observacion);
    }

    [Fact]
    public async Task Tomar_pone_en_revision_y_registra_revisor()
    {
        var (datos, _, _, rev, p, id) = await EntornoRevision("ate-tom");
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync(Url(p, id, "tomar"), null)).StatusCode);
        await using var db = datos.Admin();
        var x = await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id);
        Assert.Equal(Gente360.Dominio.Expediente.Atestados.EstadoVerificacion.EnRevision, x.EstadoVerificacion);
        Assert.NotNull(x.EnRevisionPor);
        Assert.True(await db.Bitacora.AnyAsync(b => b.Accion == "atestado_tomado" && b.EntidadId == id.ToString()));
        // re-tomar esta permitido
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync(Url(p, id, "tomar"), null)).StatusCode);
    }

    [Fact]
    public async Task Verificar_marca_verificado_con_auditoria()
    {
        var (datos, _, _, rev, p, id) = await EntornoRevision("ate-vfy");
        await rev.PostAsync(Url(p, id, "tomar"), null);
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAprobarAsync(Url(p, id, "verificar"))).StatusCode);
        await using var db = datos.Admin();
        var x = await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id);
        Assert.Equal(Gente360.Dominio.Expediente.Atestados.EstadoVerificacion.Verificado, x.EstadoVerificacion);
        Assert.NotNull(x.VerificadoPor);
        Assert.NotNull(x.FechaVerificacion);
        Assert.Null(x.EnRevisionPor);
        Assert.True(await db.Bitacora.AnyAsync(b => b.Accion == "atestado_verificado" && b.EntidadId == id.ToString()));
        // ya verificado: transicion ilegal
        Assert.Equal(HttpStatusCode.Conflict, (await rev.PostAprobarAsync(Url(p, id, "verificar"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await rev.PostAsync(Url(p, id, "tomar"), null)).StatusCode);
    }

    [Theory]
    [InlineData("rechazar", "Rechazado")]
    [InlineData("subsanacion", "RequiereSubsanacion")]
    public async Task Rechazar_y_subsanar_guardan_motivo_y_exigen_motivo(string accion, string esperado)
    {
        var (datos, _, _, rev, p, id) = await EntornoRevision("ate-" + accion[..4]);
        Assert.Equal(HttpStatusCode.BadRequest, (await rev.PostAsJsonAsync(Url(p, id, accion), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await rev.PostAsJsonAsync(Url(p, id, accion), new { motivo = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await rev.PostAsJsonAsync(Url(p, id, accion), new { motivo = new string('x', 1001) })).StatusCode);
        Assert.Equal("Pendiente", (await Estado(datos, id)).Estado);

        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsJsonAsync(Url(p, id, accion), new { motivo = "Documento ilegible" })).StatusCode);
        var (estado, obs) = await Estado(datos, id);
        Assert.Equal(esperado, estado);
        Assert.Equal("Documento ilegible", obs);
        // transicion ilegal desde un estado ya resuelto
        Assert.Equal(HttpStatusCode.Conflict, (await rev.PostAprobarAsync(Url(p, id, "verificar"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await rev.PostAsJsonAsync(Url(p, id, accion), new { motivo = "otra" })).StatusCode);
    }

    [Fact]
    public async Task Separacion_de_deberes_impide_revisar_lo_que_uno_creo()
    {
        var (datos, inst, _, p) = await NombramientosTests.Entorno(pg, "ate-sod");
        // el creador ademas tiene el permiso de verificador
        var dual = datos.Cliente(await datos.Usuario(inst, "dual@ate-sod.test", permisos: [("personas", "ver"), ("personas", "editar"), ("atestados", "verificar"), ("personas", "ver.todas")]), inst);
        var id = (await (await dual.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.Conflict, (await dual.PostAprobarAsync(Url(p, id, "verificar"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await dual.PostAsJsonAsync(Url(p, id, "rechazar"), new { motivo = "m" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await dual.PostAsJsonAsync(Url(p, id, "subsanacion"), new { motivo = "m" })).StatusCode);
        Assert.Equal("Pendiente", (await Estado(datos, id)).Estado);

        // otro verificador si puede
        var otro = datos.Cliente(await datos.Usuario(inst, "otro@ate-sod.test", permisos: [("atestados", "verificar"), ("personas", "ver.todas")]), inst);
        Assert.Equal(HttpStatusCode.OK, (await otro.PostAprobarAsync(Url(p, id, "verificar"))).StatusCode);
    }

    [Fact]
    public async Task Revision_aisla_instituciones_y_valida_ruta()
    {
        var (_, _, _, rev, p, id) = await EntornoRevision("ate-rv1");
        var (_, _, _, rev2, _, _) = await EntornoRevision("ate-rv2");
        Assert.Equal(HttpStatusCode.NotFound, (await rev2.PostAprobarAsync(Url(p, id, "verificar"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rev.PostAprobarAsync(Url(p, id + 9999, "verificar"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rev.PostAprobarAsync($"/personas/{p + 9999}/atestados/capacitaciones/{id}/verificar")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rev.PostAprobarAsync($"/personas/{p}/atestados/otros/{id}/verificar")).StatusCode);
    }

    [Fact]
    public async Task Tomar_por_el_creador_esta_permitido()
    {
        var (datos, inst, _, p) = await NombramientosTests.Entorno(pg, "ate-tcr");
        var dual = datos.Cliente(await datos.Usuario(inst, "dual@ate-tcr.test", permisos: [("personas", "ver"), ("personas", "editar"), ("atestados", "verificar"), ("personas", "ver.todas")]), inst);
        var id = (await (await dual.PostAsJsonAsync($"/personas/{p}/atestados/capacitaciones", Cap())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        // la separacion de deberes no aplica a tomar
        Assert.Equal(HttpStatusCode.OK, (await dual.PostAsync(Url(p, id, "tomar"), null)).StatusCode);
        Assert.Equal("EnRevision", (await Estado(datos, id)).Estado);
    }

    [Fact]
    public async Task Tomar_un_atestado_resuelto_es_409()
    {
        var (datos, _, _, rev, p, id) = await EntornoRevision("ate-trs");
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsJsonAsync(Url(p, id, "rechazar"), new { motivo = "Ilegible" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await rev.PostAsync(Url(p, id, "tomar"), null)).StatusCode);
        Assert.Equal("Rechazado", (await Estado(datos, id)).Estado);
    }

    private static string UrlAte(long p, long id, string? accion = null) =>
        $"/personas/{p}/atestados/capacitaciones/{id}" + (accion is null ? "" : "/" + accion);

    private async Task<(DatosTenant Datos, HttpClient Editor, HttpClient Revisor, long Persona, long Id)> EntornoEdicion(string codigo)
    {
        var (datos, inst, _, rev, p, id) = await EntornoRevision(codigo);
        var editor = datos.Cliente(await datos.Usuario(inst, $"edit@{codigo}.test", permisos: [("expediente", "editar"), ("personas", "ver.todas")]), inst);
        return (datos, editor, rev, p, id);
    }

    [Fact]
    public async Task Editar_en_subsanacion_cambia_contenido_y_mantiene_estado()
    {
        var (datos, editor, rev, p, id) = await EntornoEdicion("ate-es1");
        await rev.PostAsJsonAsync(Url(p, id, "subsanacion"), new { motivo = "Falta certificado" });
        Assert.Equal(HttpStatusCode.NoContent, (await editor.PutAsJsonAsync(UrlAte(p, id), Cap(horas: 16))).StatusCode);
        await using var db = datos.Admin();
        var x = await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id);
        Assert.Equal(16m, x.Horas);
        Assert.Equal(Gente360.Dominio.Expediente.Atestados.EstadoVerificacion.RequiereSubsanacion, x.EstadoVerificacion);
        Assert.Equal("Falta certificado", x.Observacion);
        Assert.True(await db.Bitacora.AnyAsync(b => b.Accion == "atestado_editado" && b.EntidadId == id.ToString()));
    }

    [Fact]
    public async Task Editar_un_verificado_lo_regresa_a_pendiente()
    {
        var (datos, editor, rev, p, id) = await EntornoEdicion("ate-es2");
        await rev.PostAprobarAsync(Url(p, id, "verificar"));
        Assert.Equal(HttpStatusCode.NoContent, (await editor.PutAsJsonAsync(UrlAte(p, id), Cap(horas: 20))).StatusCode);
        await using var db = datos.Admin();
        var x = await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id);
        Assert.Equal(20m, x.Horas);
        Assert.Equal(Gente360.Dominio.Expediente.Atestados.EstadoVerificacion.Pendiente, x.EstadoVerificacion);
        Assert.Null(x.VerificadoPor);
        Assert.Null(x.FechaVerificacion);
    }

    [Theory]
    [InlineData("pendiente")]
    [InlineData("enrevision")]
    [InlineData("rechazado")]
    public async Task Editar_en_otros_estados_es_409(string estado)
    {
        var (_, editor, rev, p, id) = await EntornoEdicion("ate-e4" + estado[..3]);
        if (estado == "enrevision") await rev.PostAsync(Url(p, id, "tomar"), null);
        if (estado == "rechazado") await rev.PostAsJsonAsync(Url(p, id, "rechazar"), new { motivo = "m" });
        Assert.Equal(HttpStatusCode.Conflict, (await editor.PutAsJsonAsync(UrlAte(p, id), Cap())).StatusCode);
    }

    [Fact]
    public async Task Editar_valida_los_campos_como_el_alta()
    {
        var (datos, editor, rev, p, id) = await EntornoEdicion("ate-ev");
        await rev.PostAsJsonAsync(Url(p, id, "subsanacion"), new { motivo = "m" });
        Assert.Equal(HttpStatusCode.BadRequest, (await editor.PutAsJsonAsync(UrlAte(p, id), Cap(horas: 0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await editor.PutAsJsonAsync(UrlAte(p, id), Cap(modalidad: "Inexistente"))).StatusCode);
        await using var db = datos.Admin();
        Assert.Equal(8m, (await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id)).Horas);
    }

    [Fact]
    public async Task Reenviar_desde_subsanacion_pasa_a_pendiente_y_limpia_observacion()
    {
        var (datos, editor, rev, p, id) = await EntornoEdicion("ate-re1");
        await rev.PostAsJsonAsync(Url(p, id, "subsanacion"), new { motivo = "Falta algo" });
        Assert.Equal(HttpStatusCode.NoContent, (await editor.PostAsync(UrlAte(p, id, "reenviar"), null)).StatusCode);
        var (estado, obs) = await Estado(datos, id);
        Assert.Equal("Pendiente", estado);
        Assert.Null(obs);
        await using var db = datos.Admin();
        Assert.True(await db.Bitacora.AnyAsync(b => b.Accion == "atestado_reenviado" && b.EntidadId == id.ToString()));
        // ya no esta en subsanacion
        Assert.Equal(HttpStatusCode.Conflict, (await editor.PostAsync(UrlAte(p, id, "reenviar"), null)).StatusCode);
    }

    [Fact]
    public async Task Edicion_exige_permiso_y_alcance()
    {
        var (datos, editor, rev, p, id) = await EntornoEdicion("ate-ep");
        await rev.PostAsJsonAsync(Url(p, id, "subsanacion"), new { motivo = "m" });
        // sin expediente.editar (el verificador no lo tiene) -> 403
        Assert.Equal(HttpStatusCode.Forbidden, (await rev.PutAsJsonAsync(UrlAte(p, id), Cap())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rev.PostAsync(UrlAte(p, id, "reenviar"), null)).StatusCode);
        // con permiso pero fuera de la institucion/alcance -> 404
        var (_, otroEditor, otroRev, _, _) = await EntornoEdicion("ate-ep2");
        Assert.Equal(HttpStatusCode.NotFound, (await otroEditor.PutAsJsonAsync(UrlAte(p, id), Cap())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otroEditor.PostAsync(UrlAte(p, id, "reenviar"), null)).StatusCode);
        // id de persona distinto -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await editor.PutAsJsonAsync(UrlAte(p + 9999, id), Cap())).StatusCode);
    }

    [Fact]
    public async Task Editar_sin_opcionales_los_deja_en_null()
    {
        var (datos, editor, rev, p, id) = await EntornoEdicion("ate-ono");
        await rev.PostAsJsonAsync(Url(p, id, "subsanacion"), new { motivo = "m" });
        var cuerpo = new { nombre = "Curso", modalidad = "Aprovechamiento", horas = 8, fechaInicio = "2024-03-01" };
        Assert.Equal(HttpStatusCode.NoContent, (await editor.PutAsJsonAsync(UrlAte(p, id), cuerpo)).StatusCode);
        await using var db = datos.Admin();
        var x = await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id);
        Assert.Null(x.AreaTematica);
        Assert.Null(x.Certificado);
        Assert.Null(x.EntidadOrganizadora);
        Assert.Null(x.FechaFin);
    }

    [Fact]
    public async Task Editar_con_tipo_que_no_calza_es_404()
    {
        var (_, editor, rev, p, id) = await EntornoEdicion("ate-etp");
        await rev.PostAsJsonAsync(Url(p, id, "subsanacion"), new { motivo = "m" });
        Assert.Equal(HttpStatusCode.NotFound, (await editor.PutAsJsonAsync($"/personas/{p}/atestados/grados/{id}", await Grado())).StatusCode);
    }

    // Inc 22: step-up solo en verificar (tomar sigue sin cabeceras).
    [Fact]
    public async Task StepUp_verificar_sin_cabeceras_400_y_con_clave_correcta_verifica()
    {
        var (datos, _, _, rev, p, id) = await EntornoRevision("ate-su");
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync(Url(p, id, "tomar"), null)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await rev.PostAsync(Url(p, id, "verificar"), null)).StatusCode);
        await using (var db = datos.Admin())
            Assert.Equal(Gente360.Dominio.Expediente.Atestados.EstadoVerificacion.EnRevision, (await db.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id)).EstadoVerificacion);

        Assert.Equal(HttpStatusCode.OK, (await rev.PostAprobarAsync(Url(p, id, "verificar"))).StatusCode);
        await using var db2 = datos.Admin();
        Assert.Equal(Gente360.Dominio.Expediente.Atestados.EstadoVerificacion.Verificado, (await db2.Capacitaciones.AsNoTracking().SingleAsync(a => a.Id == id)).EstadoVerificacion);
    }
}
