using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Planillas;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 28, parametros nacionales: los propone y aprueba la plataforma (dos personas distintas), con vigencia sin
/// traslape (exclusion en la BD), inmutables una vez aprobados (trigger proteger_aprobado) y legibles por toda
/// institucion; solo una sesion SIN institucion escribe (RLS). Cada prueba usa codigos propios: la BD es compartida.
/// </summary>
public class ParametroNacionalTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const long Proponente = 910001;
    private const long Aprobador = 910002;

    private sealed record ParametroDto(long Id, string Codigo, string Tipo, JsonElement Valor, DateOnly VigenteDesde,
        DateOnly? VigenteHasta, string Norma, string Estado, long PropuestoPor, long? ResueltoPor);
    private sealed record ResultadoImportacion(int Creados, int Omitidos);
    private sealed class RelojFijo(DateOnly hoy) : IReloj { public DateOnly HoyCR() => hoy; }

    private HttpClient Plataforma(long actor)
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", actor.ToString());
        c.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        return c;
    }

    private static string Codigo(string prefijo) => (prefijo + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private static object Monto(string codigo, string monto, string desde, string? hasta = null, string? norma = "Decreto de prueba") =>
        new { codigo, tipo = "Monto", valor = new { monto }, vigenteDesde = desde, vigenteHasta = hasta, norma };

    private async Task<ParametroDto> Proponer(object cuerpo, long actor = Proponente)
    {
        var r = await Plataforma(actor).PostAsJsonAsync("/plataforma/planillas/parametros", cuerpo);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ParametroDto>())!;
    }

    private Task<HttpResponseMessage> Aprobar(long id, long actor = Aprobador) =>
        Plataforma(actor).PostAsync($"/plataforma/planillas/parametros/{id}/aprobar", null);

    private async Task<ParametroDto> Aprobado(object cuerpo)
    {
        var p = await Proponer(cuerpo);
        var r = await Aprobar(p.Id);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ParametroDto>())!;
    }

    private async Task<List<ParametroDto>> Listar(string codigo) =>
        (await Plataforma(Proponente).GetFromJsonAsync<List<ParametroDto>>($"/plataforma/planillas/parametros?codigo={codigo}"))!;

    /// <summary>Conexion del rol de la app (RLS real) con la institucion dada o, si null, como sesion de plataforma.</summary>
    private async Task<NpgsqlConnection> ConexionApp(long? institucion)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", institucion?.ToString() ?? "");
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    private static async Task<int> Ejecutar(NpgsqlConnection cn, string sql, long id)
    {
        await using var cmd = new NpgsqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("id", id);
        return await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string> SqlState(Func<Task> accion) =>
        (await Assert.ThrowsAsync<PostgresException>(accion)).SqlState;

    [Fact]
    public async Task Proponer_exige_norma_y_vigencia()
    {
        var c = Plataforma(Proponente);
        var codigo = Codigo("PRP");
        foreach (var malo in new object[]
                 {
                     Monto(codigo, "100.00", "2027-01-01", norma: null),
                     Monto(codigo, "100.00", "2027-01-01", norma: "   "),
                     new { codigo, tipo = "Monto", valor = new { monto = "100.00" }, norma = "Decreto" }, // sin vigenteDesde
                     Monto(codigo, "100.00", "2027-01-01", hasta: "2027-01-01"),
                     Monto(codigo, "100.00", "2027-01-01", hasta: "2026-12-31"),
                     new { codigo, tipo = "Monto", valor = new { monto = 100 }, vigenteDesde = "2027-01-01", norma = "Decreto" },
                     new { codigo, tipo = "Otro", valor = new { monto = "100.00" }, vigenteDesde = "2027-01-01", norma = "Decreto" },
                     new { codigo = "minusculas y espacios", tipo = "Monto", valor = new { monto = "1" }, vigenteDesde = "2027-01-01", norma = "D" },
                 })
        {
            var r = await c.PostAsJsonAsync("/plataforma/planillas/parametros", malo);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
        Assert.Empty(await Listar(codigo));

        var p = await Proponer(Monto(codigo, "100.00", "2027-01-01", "2028-01-01"));
        Assert.Equal(("Propuesto", Proponente, (long?)null), (p.Estado, p.PropuestoPor, p.ResueltoPor));
        Assert.Equal(new DateOnly(2027, 1, 1), p.VigenteDesde);
        Assert.Equal("100.00", p.Valor.GetProperty("monto").GetString());

        // Misma vigencia del mismo codigo, pendiente: no se duplica.
        Assert.Equal(HttpStatusCode.Conflict,
            (await c.PostAsJsonAsync("/plataforma/planillas/parametros", Monto(codigo, "200.00", "2027-01-01"))).StatusCode);

        await using var db = new DatosTenant(pg).Admin();
        var b = await db.Bitacora.AsNoTracking().Where(x => x.Accion == "parametro_nacional_propuesto" && x.EntidadId == p.Id.ToString()).SingleAsync();
        Assert.Null(b.InstitucionId);
        Assert.Equal(Proponente, b.UsuarioId);
        Assert.Contains(codigo, b.ValorAnterior);
        Assert.DoesNotContain("100.00", b.ValorAnterior);
        Assert.DoesNotContain("monto", b.ValorAnterior);
    }

    [Fact]
    public async Task Quien_propone_no_aprueba()
    {
        var codigo = Codigo("DOS");
        var p = await Proponer(Monto(codigo, "100.00", "2027-01-01"));

        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(p.Id, Proponente)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Plataforma(Proponente).PostAsync($"/plataforma/planillas/parametros/{p.Id}/rechazar", null)).StatusCode);
        Assert.Equal("Propuesto", (await Listar(codigo)).Single().Estado);

        // La BD lo impide aunque se salte la aplicacion.
        await using (var cn = await ConexionApp(null))
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                "UPDATE planilla.parametro_nacional SET resuelto_por = propuesto_por, resuelto_en = now() WHERE id = @id", p.Id)));

        var r = await Aprobar(p.Id, Aprobador);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var a = (await r.Content.ReadFromJsonAsync<ParametroDto>())!;
        Assert.Equal(("Aprobado", Aprobador), (a.Estado, a.ResueltoPor));

        // Rechazar: tambien otra persona, y solo lo pendiente.
        var q = await Proponer(Monto(codigo, "300.00", "2028-01-01"));
        var rech = await Plataforma(Aprobador).PostAsync($"/plataforma/planillas/parametros/{q.Id}/rechazar", null);
        Assert.Equal(HttpStatusCode.OK, rech.StatusCode);
        Assert.Equal("Rechazado", (await Listar(codigo)).Single(x => x.Id == q.Id).Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(q.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Aprobar(987654321)).StatusCode);
    }

    [Fact]
    public async Task Aprobar_cierra_la_vigencia_anterior_en_la_misma_transaccion()
    {
        var codigo = Codigo("CIE");
        var p1 = await Aprobado(Monto(codigo, "100.00", "2026-01-01"));
        Assert.Null(p1.VigenteHasta);

        var p2 = await Aprobado(Monto(codigo, "200.00", "2027-01-01"));

        var todos = await Listar(codigo);
        Assert.Equal(new DateOnly(2027, 1, 1), todos.Single(x => x.Id == p1.Id).VigenteHasta);
        Assert.Equal(("Aprobado", (DateOnly?)null), (todos.Single(x => x.Id == p2.Id).Estado, todos.Single(x => x.Id == p2.Id).VigenteHasta));
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(p2.Id)).StatusCode); // ya no esta pendiente

        await using var db = new DatosTenant(pg).Admin();
        var b = await db.Bitacora.AsNoTracking().Where(x => x.Accion == "parametro_nacional_aprobado" && x.EntidadId == p2.Id.ToString()).SingleAsync();
        Assert.Equal(Aprobador, b.UsuarioId);
        Assert.Contains(p1.Id.ToString(), b.ValorAnterior); // la vigencia cerrada queda trazada por id
        Assert.DoesNotContain("200.00", b.ValorAnterior);
    }

    [Fact]
    public async Task Traslape_responde_409_y_no_cambia_nada()
    {
        var codigo = Codigo("TRA");
        var p1 = await Aprobado(Monto(codigo, "100.00", "2026-01-01", "2028-01-01"));
        var p2 = await Proponer(Monto(codigo, "200.00", "2027-01-01"));

        var r = await Aprobar(p2.Id);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);

        var todos = await Listar(codigo);
        Assert.Equal(("Aprobado", (DateOnly?)new DateOnly(2028, 1, 1)), (todos.Single(x => x.Id == p1.Id).Estado, todos.Single(x => x.Id == p1.Id).VigenteHasta));
        Assert.Equal(("Propuesto", (long?)null), (todos.Single(x => x.Id == p2.Id).Estado, todos.Single(x => x.Id == p2.Id).ResueltoPor));

        // Con una vigencia abierta posterior, una propuesta anterior que la traslapa tampoco cambia nada.
        var codigo2 = Codigo("TRB");
        var q1 = await Aprobado(Monto(codigo2, "100.00", "2027-01-01"));
        var q2 = await Proponer(Monto(codigo2, "50.00", "2026-06-01", "2027-06-01"));
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(q2.Id)).StatusCode);
        var todos2 = await Listar(codigo2);
        Assert.Null(todos2.Single(x => x.Id == q1.Id).VigenteHasta);
        Assert.Equal("Propuesto", todos2.Single(x => x.Id == q2.Id).Estado);

        await using var db = new DatosTenant(pg).Admin();
        Assert.False(await db.Bitacora.AnyAsync(x => x.Accion == "parametro_nacional_aprobado"
            && (x.EntidadId == p2.Id.ToString() || x.EntidadId == q2.Id.ToString())));
    }

    [Fact]
    public async Task Aprobado_no_se_edita_ni_por_sql_directo()
    {
        var codigo = Codigo("INM");
        var a = await Aprobado(Monto(codigo, "100.00", "2026-01-01"));
        var p = await Proponer(Monto(codigo, "200.00", "2030-01-01"));

        // Sesion de plataforma: la RLS SI le deja actualizar. La conexion se suelta antes de llamar a la API (pool de 1).
        await using (var cn = await ConexionApp(null))
        {
            // Aprobado: ni valor, ni estado, ni norma junto con el cierre.
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                "UPDATE planilla.parametro_nacional SET valor = '{\"monto\": \"1.00\"}' WHERE id = @id", a.Id)));
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                "UPDATE planilla.parametro_nacional SET estado = 'Rechazado' WHERE id = @id", a.Id)));
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                "UPDATE planilla.parametro_nacional SET vigente_hasta = '2027-01-01', norma = 'otra' WHERE id = @id", a.Id)));
            // Cerrar la vigencia abierta SI se permite (y solo una vez).
            Assert.Equal(1, await Ejecutar(cn, "UPDATE planilla.parametro_nacional SET vigente_hasta = '2027-01-01' WHERE id = @id", a.Id));
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                "UPDATE planilla.parametro_nacional SET vigente_hasta = '2028-01-01' WHERE id = @id", a.Id)));
            // Nadie lo elimina: sin GRANT DELETE.
            Assert.Equal("42501", await SqlState(() => Ejecutar(cn, "DELETE FROM planilla.parametro_nacional WHERE id = @id", a.Id)));

            // Lo no aprobado si se edita; el estado no admite NULL (la funcion compara con <>).
            Assert.Equal(1, await Ejecutar(cn, "UPDATE planilla.parametro_nacional SET norma = 'Decreto corregido' WHERE id = @id", p.Id));
            Assert.Equal("23502", await SqlState(() => Ejecutar(cn, "UPDATE planilla.parametro_nacional SET estado = NULL WHERE id = @id", p.Id)));
        }

        var final = (await Listar(codigo)).Single(x => x.Id == a.Id);
        Assert.Equal(("Aprobado", "100.00", (DateOnly?)new DateOnly(2027, 1, 1)),
            (final.Estado, final.Valor.GetProperty("monto").GetString(), final.VigenteHasta));
    }

    [Fact]
    public async Task Vigente_en_31_dic_y_1_ene_devuelve_valores_distintos()
    {
        var codigo = Codigo("VIG");
        await Aprobado(Monto(codigo, "100.00", "2026-01-01"));
        await Aprobado(Monto(codigo, "200.00", "2027-01-01"));
        await Proponer(Monto(codigo, "999.00", "2027-06-01")); // pendiente: no cuenta

        var inst = await new DatosTenant(pg).Institucion("pn-vigente");
        await using var db = pg.CrearPlanillasApp(new ContextoPrueba { InstitucionId = inst }); // la institucion lee
        IParametrosLegales legales = new ParametrosLegales(db);

        Assert.Equal(100.00m, (await legales.VigenteAsync(codigo, new DateOnly(2026, 12, 31), default))!.Valor.Monto);
        var enero = (await legales.VigenteAsync(codigo, new DateOnly(2027, 1, 1), default))!;
        Assert.Equal((200.00m, TipoParametro.Monto, "Decreto de prueba"), (enero.Valor.Monto!.Value, enero.Tipo, enero.Norma));
        Assert.Equal(200.00m, (await legales.VigenteAsync(codigo, new DateOnly(2027, 7, 1), default))!.Valor.Monto);
        Assert.Null(await legales.VigenteAsync(codigo, new DateOnly(2025, 12, 31), default));
        Assert.Null(await legales.VigenteAsync("NO_EXISTE", new DateOnly(2027, 1, 1), default));
    }

    [Fact]
    public async Task Sesion_de_institucion_lee_pero_no_escribe()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("pn-inst");
        var admin = await d.Usuario(inst, "adm@pn-inst.test", admin: true);
        var codigo = Codigo("INS");
        var a = await Aprobado(Monto(codigo, "100.00", "2026-01-01"));

        // HTTP: los endpoints de plataforma no admiten a una institucion, ni siquiera con el rol de plataforma.
        var c = d.Cliente(admin, inst);
        c.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/plataforma/planillas/parametros", Monto(Codigo("X"), "1", "2027-01-01"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/plataforma/planillas/parametros")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/plataforma/planillas/parametros/{a.Id}/aprobar", null)).StatusCode);

        // BD: con app.institucion_id fijado, lee pero no inserta ni actualiza.
        await using (var cn = await ConexionApp(inst))
        {
            await using (var sel = new NpgsqlCommand("SELECT count(*) FROM planilla.parametro_nacional WHERE id = @id", cn))
            {
                sel.Parameters.AddWithValue("id", a.Id);
                Assert.Equal(1L, (long)(await sel.ExecuteScalarAsync())!);
        }
        Assert.Equal("42501", await SqlState(() => Ejecutar(cn,
            @"INSERT INTO planilla.parametro_nacional (codigo, tipo, valor, vigente_desde, norma, estado, propuesto_por, propuesto_en)
              VALUES ('INTRUSO', 'Monto', '{""monto"": ""1""}', '2027-01-01', 'x', 'Propuesto', @id, now())", 1)));
        Assert.Equal(0, await Ejecutar(cn, "UPDATE planilla.parametro_nacional SET vigente_hasta = '2027-01-01' WHERE id = @id", a.Id));
        }
        Assert.Null((await Listar(codigo)).Single().VigenteHasta);
    }

    [Fact]
    public async Task Ciclo_de_aprobacion_se_impone_en_bd_tambien_por_sql_directo()
    {
        var codigo = Codigo("CIC");
        var pendiente = await Proponer(Monto(codigo, "100.00", "2027-01-01"));
        var rechazado = await Proponer(Monto(codigo, "200.00", "2028-01-01"));
        Assert.Equal(HttpStatusCode.OK,
            (await Plataforma(Aprobador).PostAsync($"/plataforma/planillas/parametros/{rechazado.Id}/rechazar", null)).StatusCode);

        // Sesion de plataforma (la RLS SI le deja escribir); la conexion se suelta antes de volver a la API (pool de 1).
        await using (var cn = await ConexionApp(null))
        {
            // INSERT de un Aprobado sin quien lo resuelva.
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                $@"INSERT INTO planilla.parametro_nacional (codigo, tipo, valor, vigente_desde, norma, estado, propuesto_por, propuesto_en)
                   VALUES ('{codigo}', 'Monto', '{{""monto"": ""1""}}', '2030-01-01', 'x', 'Aprobado', @id, now())", Proponente)));
            // Propuesto -> Aprobado sin resolutor.
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                "UPDATE planilla.parametro_nacional SET estado = 'Aprobado' WHERE id = @id", pendiente.Id)));
            // Rechazado es definitivo: ni a Aprobado (aun con resolutor valido), ni de vuelta a Propuesto, ni cambia datos.
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                $"UPDATE planilla.parametro_nacional SET estado = 'Aprobado', resuelto_por = {Aprobador}, resuelto_en = now() WHERE id = @id",
                rechazado.Id)));
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                "UPDATE planilla.parametro_nacional SET estado = 'Propuesto', resuelto_por = NULL, resuelto_en = NULL WHERE id = @id",
                rechazado.Id)));
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                "UPDATE planilla.parametro_nacional SET valor = '{\"monto\": \"1.00\"}' WHERE id = @id", rechazado.Id)));
            Assert.Equal("23514", await SqlState(() => Ejecutar(cn,
                "UPDATE planilla.parametro_nacional SET vigente_desde = '2029-01-01' WHERE id = @id", rechazado.Id)));
        }

        // Por la API: aprobar o rechazar un Rechazado responde 409 y no lo cambia.
        Assert.Equal(HttpStatusCode.Conflict, (await Aprobar(rechazado.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Plataforma(Aprobador).PostAsync($"/plataforma/planillas/parametros/{rechazado.Id}/rechazar", null)).StatusCode);
        var todos = await Listar(codigo);
        Assert.Equal(("Rechazado", "200.00"), (todos.Single(x => x.Id == rechazado.Id).Estado,
            todos.Single(x => x.Id == rechazado.Id).Valor.GetProperty("monto").GetString()));
        Assert.Equal("Propuesto", todos.Single(x => x.Id == pendiente.Id).Estado);
        Assert.DoesNotContain(todos, x => x.VigenteDesde == new DateOnly(2030, 1, 1));
    }

    [Fact]
    public async Task Aprobar_un_valor_corrompido_por_sql_se_rechaza_y_no_cambia_nada()
    {
        var codigo = Codigo("COR");
        var p = await Proponer(Monto(codigo, "100.00", "2027-01-01"));
        await using (var cn = await ConexionApp(null)) // un Propuesto si se edita por SQL: se le deja un numero JSON
            Assert.Equal(1, await Ejecutar(cn, "UPDATE planilla.parametro_nacional SET valor = '{\"monto\": 100}' WHERE id = @id", p.Id));

        var r = await Aprobar(p.Id);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.DoesNotContain("100", await r.Content.ReadAsStringAsync());
        var fila = (await Listar(codigo)).Single();
        Assert.Equal(("Propuesto", (long?)null), (fila.Estado, fila.ResueltoPor));

        // Nunca llega a la lectura del calculo.
        var inst = await new DatosTenant(pg).Institucion("pn-corrupto");
        await using var db = pg.CrearPlanillasApp(new ContextoPrueba { InstitucionId = inst });
        Assert.Null(await new ParametrosLegales(db).VigenteAsync(codigo, new DateOnly(2027, 6, 1), default));
    }

    private static string RutaArchivoInicial()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var ruta = Path.Combine(dir.FullName, "docs", "planillas", "planillas-parametros-nacionales-2027.json");
            if (File.Exists(ruta)) return ruta;
        }
        throw new FileNotFoundException("No se encontro docs/planillas/planillas-parametros-nacionales-2027.json");
    }

    [Fact]
    public async Task Importar_valida_todo_antes_de_guardar_y_no_duplica()
    {
        var c = Plataforma(Proponente);
        var bueno = Codigo("IMB");
        var malo = Codigo("IMM");

        // Uno valido y uno con coma decimal: no se guarda ninguno.
        var r = await c.PostAsJsonAsync("/plataforma/planillas/parametros/importar", new object[]
        {
            Monto(bueno, "10.00", "2027-01-01"),
            new { codigo = malo, tipo = "Tasa", valor = new { tasa = "0,05" }, vigenteDesde = "2027-01-01", norma = "D" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("[1]", await r.Content.ReadAsStringAsync()); // senala la entrada que fallo
        Assert.Empty(await Listar(bueno));
        Assert.Empty(await Listar(malo));

        // Duplicado dentro del mismo archivo: tampoco.
        r = await c.PostAsJsonAsync("/plataforma/planillas/parametros/importar",
            new[] { Monto(bueno, "10.00", "2027-01-01"), Monto(bueno, "11.00", "2027-01-01") });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Empty(await Listar(bueno));

        // El archivo inicial entregado con el plan: 17 propuestas, ninguna aprobada; reimportar no duplica.
        var contenido = await File.ReadAllTextAsync(RutaArchivoInicial());
        using var archivo = JsonDocument.Parse(contenido);
        var pares = archivo.RootElement.EnumerateArray()
            .Select(e => (e.GetProperty("codigo").GetString()!, DateOnly.Parse(e.GetProperty("vigenteDesde").GetString()!))).ToList();
        Assert.Equal(17, pares.Count);

        async Task<List<ParametroDto>> DelArchivo()
        {
            var todos = await c.GetFromJsonAsync<List<ParametroDto>>("/plataforma/planillas/parametros");
            return todos!.Where(p => pares.Contains((p.Codigo, p.VigenteDesde))).ToList();
        }

        var primera = await c.PostAsync("/plataforma/planillas/parametros/importar", new StringContent(contenido, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, primera.StatusCode);
        Assert.Equal(new ResultadoImportacion(17, 0), await primera.Content.ReadFromJsonAsync<ResultadoImportacion>());
        var importados = await DelArchivo();
        Assert.Equal(17, importados.Count);
        Assert.All(importados, p => Assert.Equal(("Propuesto", Proponente), (p.Estado, p.PropuestoPor)));
        Assert.Contains(importados, p => p.Codigo == "MINIMO_INEMBARGABLE");
        Assert.Equal("923000.00", importados.Single(p => p.Codigo == "RENTA_TRAMOS").Valor.GetProperty("tramos")[0].GetProperty("hasta").GetString());

        var segunda = await c.PostAsync("/plataforma/planillas/parametros/importar", new StringContent(contenido, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, segunda.StatusCode);
        Assert.Equal(new ResultadoImportacion(0, 17), await segunda.Content.ReadFromJsonAsync<ResultadoImportacion>());
        Assert.Equal(17, (await DelArchivo()).Count);

        await using var db = new DatosTenant(pg).Admin();
        var b = await db.Bitacora.AsNoTracking().Where(x => x.Accion == "parametros_nacionales_importados" && x.UsuarioId == Proponente).ToListAsync();
        Assert.NotEmpty(b);
        Assert.All(b, x => Assert.DoesNotContain("923000", x.ValorAnterior ?? ""));
    }

    private GeneradorNormativaPlanillas Generador(long inst, DateOnly hoy, out Func<ValueTask> liberar)
    {
        var ctx = new ContextoPrueba { InstitucionId = inst };
        var db = pg.CrearContextoApp(ctx);
        var pl = pg.CrearPlanillasApp(ctx);
        liberar = async () => { await db.DisposeAsync(); await pl.DisposeAsync(); };
        return new GeneradorNormativaPlanillas(db, pl, new NotificacionRepositorio(db), new EntregaRepositorio(db),
            new ResolutorDestinatarios(db), new RelojFijo(hoy));
    }

    private async Task<int> Generar(long inst, DateOnly hoy)
    {
        var g = Generador(inst, hoy, out var liberar);
        try { return await g.GenerarAsync(inst, default); }
        finally { await liberar(); }
    }

    private static async Task<List<Notificacion>> Notificaciones(DatosTenant d, long inst, string tipo)
    {
        await using var db = d.Admin();
        return await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == inst && x.Tipo == tipo).ToListAsync();
    }

    private static async Task Modulos(DatosTenant d, long inst, string json)
    {
        await using var db = d.Admin();
        await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = {0}::jsonb WHERE id = {1}", json, inst);
    }

    private const string Tramos2031 = "Decreto de prueba, periodo 2031";

    private static object Tramos(string desde, string? hasta) => new
    {
        codigo = "RENTA_TRAMOS", tipo = "Tramos",
        valor = new { tramos = new object[]
        {
            new { desde = "0.00", hasta = (string?)"777000.00", tasa = "0" },
            new { desde = "777000.00", hasta = (string?)null, tasa = "0.10" },
        } },
        vigenteDesde = desde, vigenteHasta = hasta, norma = Tramos2031,
    };

    [Fact]
    public async Task Sin_tramos_del_anio_siguiente_alerta_desde_el_17_de_diciembre()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("pn-faltante");
        var apagada = await d.Institucion("pn-faltante-off");
        await Modulos(d, inst, "[\"planillas\"]");
        await Modulos(d, apagada, "[\"expediente\"]");
        var config = await d.UsuarioPlanilla(inst, "conf@pn-faltante.test", "configurar");
        var solover = await d.UsuarioPlanilla(inst, "ver@pn-faltante.test", "ver");
        await d.UsuarioPlanilla(apagada, "conf@pn-faltante-off.test", "configurar");

        // 16 dias antes del 1 de enero de 2031: aun no avisa.
        await Generar(inst, new DateOnly(2030, 12, 16));
        Assert.DoesNotContain(await Notificaciones(d, inst, "planilla_normativa_faltante"), n => n.EntidadId == "RENTA_TRAMOS:2031");

        // Desde el 17 de diciembre (faltan 15 dias): avisa una sola vez a quien configura planilla.
        await Generar(inst, new DateOnly(2030, 12, 17));
        await Generar(inst, new DateOnly(2030, 12, 18));
        var faltantes = (await Notificaciones(d, inst, "planilla_normativa_faltante")).Where(n => n.EntidadId == "RENTA_TRAMOS:2031").ToList();
        var aviso = Assert.Single(faltantes);
        Assert.Equal(config, aviso.UsuarioId);
        Assert.Contains("RENTA_TRAMOS", aviso.Cuerpo);
        Assert.Contains("01/01/2031", aviso.Cuerpo);
        Assert.DoesNotContain(faltantes, n => n.UsuarioId == solover);

        // Se aprueban los tramos del periodo: ya no falta; se avisa la publicacion una sola vez, sin montos.
        var aprobado = await Aprobado(Tramos("2031-01-01", "2032-01-01"));
        await Generar(inst, new DateOnly(2030, 12, 20));
        await Generar(inst, new DateOnly(2030, 12, 21));
        var publicadas = (await Notificaciones(d, inst, "planilla_normativa_publicada")).Where(n => n.EntidadId == aprobado.Id.ToString()).ToList();
        var pub = Assert.Single(publicadas);
        Assert.Equal((config, "parametro_nacional"), (pub.UsuarioId, pub.EntidadTipo));
        Assert.Contains("RENTA_TRAMOS", pub.Cuerpo);
        Assert.Contains(Tramos2031, pub.Cuerpo);
        Assert.Contains("01/01/2031", pub.Cuerpo);
        Assert.DoesNotContain("777", pub.Cuerpo);
        Assert.DoesNotContain("0.10", pub.Cuerpo);
        await using (var db = d.Admin())
            Assert.True(await db.EntregasNotificacion.AnyAsync(e => e.InstitucionId == inst && e.NotificacionId == pub.Id));

        // El periodo siguiente (2032) vuelve a faltar desde el 17 de diciembre de 2031.
        await Generar(inst, new DateOnly(2031, 12, 16));
        Assert.DoesNotContain(await Notificaciones(d, inst, "planilla_normativa_faltante"), n => n.EntidadId == "RENTA_TRAMOS:2032");
        await Generar(inst, new DateOnly(2031, 12, 17));
        Assert.Single(await Notificaciones(d, inst, "planilla_normativa_faltante"), n => n.EntidadId == "RENTA_TRAMOS:2032");

        // Con planillas inactivo no se avisa nada.
        Assert.Equal(0, await Generar(apagada, new DateOnly(2030, 12, 17)));
        await using (var db = d.Admin())
            Assert.False(await db.Notificaciones.AnyAsync(n => n.InstitucionId == apagada && n.Tipo.StartsWith("planilla_")));
    }
}
