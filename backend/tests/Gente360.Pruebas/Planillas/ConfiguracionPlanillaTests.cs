using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Parametros;
using Gente360.Infraestructura.Planillas;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 28, configuracion de la institucion: el paquete institucional solo PROPONE valores iniciales (aguinaldo desde
/// noviembre para Gobierno central, desde diciembre para los demas) que quedan pendientes hasta que la institucion los
/// valida; excepciones institucionales a los parametros nacionales con norma, doble persona, vigencia sin traslape y
/// aislamiento por institucion; y la lista de pendientes. Cada prueba usa instituciones y codigos propios (BD compartida).
/// </summary>
public class ConfiguracionPlanillaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private const long PlataformaPropone = 920001;
    private const long PlataformaAprueba = 920002;

    private sealed record ConfiguracionDto(string? TipoInstitucion, int? AguinaldoMesInicio, bool AguinaldoValidado,
        string? FrecuenciaPago, int? RedondeoDecimales);
    private sealed record PendienteDto(string Codigo, string Mensaje, string? Referencia);
    private sealed record ExcepcionDto(long Id, string Codigo, string Tipo, JsonElement Valor, DateOnly VigenteDesde,
        DateOnly? VigenteHasta, string Norma, string Estado, long PropuestoPor, long? ResueltoPor, bool RequiereRevision);
    private sealed record VigenteDto(string Codigo, string Tipo, JsonElement Valor, string Origen, DateOnly VigenteDesde,
        DateOnly? VigenteHasta, string Norma, bool RequiereRevision);
    private sealed class RelojFijo(DateOnly hoy) : IReloj { public DateOnly HoyCR() => hoy; }

    private static string Codigo(string prefijo) => (prefijo + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private static object Monto(string codigo, string monto, string desde, string? hasta = null, string? norma = "Convencion colectiva art. 10") =>
        new { codigo, tipo = "Monto", valor = new { monto }, vigenteDesde = desde, vigenteHasta = hasta, norma };

    private HttpClient Plataforma(long actor)
    {
        var c = new FabricaApi(pg.CadenaApp).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", actor.ToString());
        c.DefaultRequestHeaders.Add("X-Roles", "admin_plataforma");
        return c;
    }

    private HttpClient Cliente(long usuario, long inst, DateOnly? hoy = null)
    {
        WebApplicationFactory<Program> f = new FabricaApi(pg.CadenaApp);
        if (hoy is { } h)
            f = f.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IReloj>(new RelojFijo(h))));
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    /// <summary>Institucion con planillas ACTIVO (el filtro RequiereModulo bloquea todo /planillas si no).</summary>
    private static async Task<long> InstitucionActiva(DatosTenant d, string codigo)
    {
        var inst = await d.Institucion(codigo);
        await using var db = d.Admin();
        await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
        return inst;
    }

    private async Task NacionalAprobado(object cuerpo)
    {
        var r = await Plataforma(PlataformaPropone).PostAsJsonAsync("/plataforma/planillas/parametros", cuerpo);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK,
            (await Plataforma(PlataformaAprueba).PostAsync($"/plataforma/planillas/parametros/{id}/aprobar", null)).StatusCode);
    }

    private static async Task<ExcepcionDto> Proponer(HttpClient c, object cuerpo)
    {
        var r = await c.PostAsJsonAsync("/planillas/parametros", cuerpo);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ExcepcionDto>())!;
    }

    private static async Task<List<ExcepcionDto>> Listar(HttpClient c, string codigo) =>
        (await c.GetFromJsonAsync<List<ExcepcionDto>>($"/planillas/parametros?codigo={codigo}"))!;

    private static async Task<List<PendienteDto>> Pendientes(HttpClient c) =>
        (await c.GetFromJsonAsync<List<PendienteDto>>("/planillas/configuracion/pendientes"))!;

    private async Task<NpgsqlConnection> ConexionApp(long institucion)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", institucion.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    [Fact]
    public async Task Autonoma_semiautonoma_y_municipalidad_proponen_aguinaldo_desde_diciembre()
    {
        foreach (var tipo in new[] { TipoInstitucionPublica.Autonoma, TipoInstitucionPublica.Semiautonoma, TipoInstitucionPublica.Municipalidad })
            Assert.Equal(12, PaqueteInstitucional.Proponer(tipo).AguinaldoMesInicio);

        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-muni");
        var c = Cliente(await d.UsuarioPlanilla(inst, "conf@cfg-muni.test", "ver", "configurar"), inst);

        var r = await c.PutAsJsonAsync("/planillas/configuracion", new { tipoInstitucion = "Municipalidad" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cfg = (await c.GetFromJsonAsync<ConfiguracionDto>("/planillas/configuracion"))!;
        // Propuesto por el paquete, NO validado: sigue en pendientes hasta que la institucion lo confirme.
        Assert.Equal(("Municipalidad", (int?)12, false), (cfg.TipoInstitucion, cfg.AguinaldoMesInicio, cfg.AguinaldoValidado));
        Assert.Contains(await Pendientes(c), p => p.Codigo == "periodo_aguinaldo");

        Assert.Equal(HttpStatusCode.OK,
            (await c.PutAsJsonAsync("/planillas/configuracion", new { aguinaldoMesInicio = 12 })).StatusCode);
        cfg = (await c.GetFromJsonAsync<ConfiguracionDto>("/planillas/configuracion"))!;
        Assert.Equal(((int?)12, true), (cfg.AguinaldoMesInicio, cfg.AguinaldoValidado));
        Assert.DoesNotContain(await Pendientes(c), p => p.Codigo == "periodo_aguinaldo");

        await using var db = d.Admin();
        var b = await db.Bitacora.AsNoTracking().Where(x => x.InstitucionId == inst && x.Accion == "configuracion_planilla_actualizada").ToListAsync();
        Assert.Equal(2, b.Count);
    }

    [Fact]
    public async Task Gobierno_central_propone_aguinaldo_desde_noviembre()
    {
        Assert.Equal(11, PaqueteInstitucional.Proponer(TipoInstitucionPublica.GobiernoCentral).AguinaldoMesInicio);

        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-gc");
        var c = Cliente(await d.UsuarioPlanilla(inst, "conf@cfg-gc.test", "ver", "configurar"), inst);
        Assert.Equal(HttpStatusCode.OK,
            (await c.PutAsJsonAsync("/planillas/configuracion", new { tipoInstitucion = "GobiernoCentral" })).StatusCode);
        var cfg = (await c.GetFromJsonAsync<ConfiguracionDto>("/planillas/configuracion"))!;
        Assert.Equal(("GobiernoCentral", (int?)11, false), (cfg.TipoInstitucion, cfg.AguinaldoMesInicio, cfg.AguinaldoValidado));

        // Valores invalidos: 400 y no cambia nada.
        foreach (var malo in new object[] { new { tipoInstitucion = "Privada" }, new { aguinaldoMesInicio = 13 }, new { frecuenciaPago = "Diaria" }, new { redondeoDecimales = 5 } })
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/planillas/configuracion", malo)).StatusCode);
        Assert.Equal(cfg, await c.GetFromJsonAsync<ConfiguracionDto>("/planillas/configuracion"));
    }

    [Fact]
    public async Task Excepcion_exige_norma_y_segunda_persona()
    {
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-exc");
        var propone = await d.UsuarioPlanilla(inst, "prop@cfg-exc.test", "ver", "configurar", "revisar");
        var revisa = await d.UsuarioPlanilla(inst, "rev@cfg-exc.test", "ver", "revisar");
        var c = Cliente(propone, inst);
        var codigo = Codigo("EXN");

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/planillas/parametros", Monto(codigo, "1.00", "2040-01-01", norma: null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/planillas/parametros", Monto(codigo, "1.00", "2040-01-01", norma: "  "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/planillas/parametros",
            new { codigo, tipo = "Monto", valor = new { monto = 1 }, vigenteDesde = "2040-01-01", norma = "x" })).StatusCode);
        Assert.Empty(await Listar(c, codigo));

        var p = await Proponer(c, Monto(codigo, "150.00", "2040-01-01"));
        Assert.Equal(("Propuesto", propone), (p.Estado, p.PropuestoPor));

        // Quien propone no resuelve, aunque tenga planilla.revisar.
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/planillas/parametros/{p.Id}/aprobar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync($"/planillas/parametros/{p.Id}/rechazar", null)).StatusCode);
        // Y la BD lo impide aunque se salte la aplicacion.
        await using (var cn = await ConexionApp(inst))
        await using (var cmd = new NpgsqlCommand(
            "UPDATE planilla.parametro_institucion SET estado = 'Aprobado', resuelto_por = propuesto_por, resuelto_en = now() WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", p.Id);
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }

        var r = await Cliente(revisa, inst).PostAsync($"/planillas/parametros/{p.Id}/aprobar", null);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var a = (await r.Content.ReadFromJsonAsync<ExcepcionDto>())!;
        Assert.Equal(("Aprobado", (long?)revisa), (a.Estado, a.ResueltoPor));
        // Resuelta: aprobar o rechazar de nuevo es 409; aprobado es inmutable salvo cerrar vigencia.
        Assert.Equal(HttpStatusCode.Conflict, (await Cliente(revisa, inst).PostAsync($"/planillas/parametros/{p.Id}/rechazar", null)).StatusCode);
        await using (var cn = await ConexionApp(inst))
        await using (var cmd = new NpgsqlCommand("UPDATE planilla.parametro_institucion SET norma = 'otra' WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", p.Id);
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }

        await using var db = d.Admin();
        var b = await db.Bitacora.AsNoTracking()
            .Where(x => x.InstitucionId == inst && x.EntidadId == p.Id.ToString() && x.Entidad == "parametro_institucion").ToListAsync();
        Assert.Equal(new[] { "parametro_institucion_aprobado", "parametro_institucion_propuesto" }, b.Select(x => x.Accion).Order());
        Assert.All(b, x => Assert.DoesNotContain("150", x.ValorAnterior ?? ""));
    }

    [Fact]
    public async Task Excepcion_aprobada_prevalece_y_al_vencer_vuelve_el_valor_nacional()
    {
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-prev");
        var otra = await InstitucionActiva(d, "cfg-prev-otra");
        var codigo = Codigo("PRV");
        await NacionalAprobado(Monto(codigo, "100.00", "2040-01-01", norma: "Decreto nacional"));

        var c = Cliente(await d.UsuarioPlanilla(inst, "prop@cfg-prev.test", "ver", "configurar"), inst);
        var rev = Cliente(await d.UsuarioPlanilla(inst, "rev@cfg-prev.test", "ver", "revisar"), inst);
        var e = await Proponer(c, Monto(codigo, "150.00", "2040-03-01", "2040-07-01"));
        var pendiente = await Proponer(c, Monto(codigo, "999.00", "2040-08-01")); // pendiente: no cuenta

        await using (var db = pg.CrearPlanillasApp(new ContextoPrueba { InstitucionId = inst }))
            Assert.Equal(OrigenParametro.Nacional, (await new ParametrosLegales(db).VigenteParaAsync(inst, codigo, new DateOnly(2040, 4, 1), default))!.Origen);
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync($"/planillas/parametros/{e.Id}/aprobar", null)).StatusCode);

        await using (var db = pg.CrearPlanillasApp(new ContextoPrueba { InstitucionId = inst }))
        {
            IParametrosLegales legales = new ParametrosLegales(db);
            async Task<(OrigenParametro, decimal?)> En(int a, int m, int dia)
            {
                var v = (await legales.VigenteParaAsync(inst, codigo, new DateOnly(a, m, dia), default))!;
                return (v.Origen, v.Parametro.Valor.Monto);
            }
            Assert.Equal((OrigenParametro.Nacional, (decimal?)100.00m), await En(2040, 2, 29));
            Assert.Equal((OrigenParametro.Institucion, (decimal?)150.00m), await En(2040, 3, 1));
            Assert.Equal((OrigenParametro.Institucion, (decimal?)150.00m), await En(2040, 6, 30));
            Assert.Equal((OrigenParametro.Nacional, (decimal?)100.00m), await En(2040, 7, 1));
            Assert.Equal((OrigenParametro.Nacional, (decimal?)100.00m), await En(2040, 9, 1)); // la pendiente no cuenta
            Assert.Null(await legales.VigenteParaAsync(inst, codigo, new DateOnly(2039, 12, 31), default));
            var v = (await legales.VigenteParaAsync(inst, codigo, new DateOnly(2040, 4, 1), default))!;
            Assert.Equal((e.Id, "Convencion colectiva art. 10", false), (v.Parametro.Id, v.Parametro.Norma, v.RequiereRevision));
        }
        // Otra institucion: solo el valor nacional (filtro explicito ademas de RLS, aunque pida la institucion ajena).
        await using (var db = pg.CrearPlanillasApp(new ContextoPrueba { InstitucionId = otra }))
        {
            var legales = new ParametrosLegales(db);
            Assert.Equal(OrigenParametro.Nacional, (await legales.VigenteParaAsync(otra, codigo, new DateOnly(2040, 4, 1), default))!.Origen);
            Assert.Equal(OrigenParametro.Nacional, (await legales.VigenteParaAsync(inst, codigo, new DateOnly(2040, 4, 1), default))!.Origen);
        }
        Assert.Equal("Propuesto", (await Listar(c, codigo)).Single(x => x.Id == pendiente.Id).Estado);
    }

    [Fact]
    public async Task Cambio_nacional_conserva_la_excepcion_y_la_marca_para_revision()
    {
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-rev");
        var codigo = Codigo("CNR");
        await NacionalAprobado(Monto(codigo, "100.00", "2040-01-01", norma: "Decreto 1"));

        var c = Cliente(await d.UsuarioPlanilla(inst, "prop@cfg-rev.test", "ver", "configurar"), inst);
        var rev = Cliente(await d.UsuarioPlanilla(inst, "rev@cfg-rev.test", "ver", "revisar"), inst);
        var e = await Proponer(c, Monto(codigo, "150.00", "2040-01-01"));
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync($"/planillas/parametros/{e.Id}/aprobar", null)).StatusCode);
        Assert.False((await Listar(c, codigo)).Single().RequiereRevision);

        await NacionalAprobado(Monto(codigo, "120.00", "2041-01-01", norma: "Decreto 2"));

        var despues = (await Listar(c, codigo)).Single();
        Assert.Equal(("Aprobado", (DateOnly?)null, "150.00", true),
            (despues.Estado, despues.VigenteHasta, despues.Valor.GetProperty("monto").GetString(), despues.RequiereRevision));
        await using var db = pg.CrearPlanillasApp(new ContextoPrueba { InstitucionId = inst });
        var v = (await new ParametrosLegales(db).VigenteParaAsync(inst, codigo, new DateOnly(2041, 6, 1), default))!;
        Assert.Equal((OrigenParametro.Institucion, (decimal?)150.00m, true), (v.Origen, v.Parametro.Valor.Monto, v.RequiereRevision));
    }

    [Fact]
    public async Task Pendientes_enumera_lo_que_falta()
    {
        var hoy = new DateOnly(2043, 3, 15);
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-pend");
        var conf = await d.UsuarioPlanilla(inst, "conf@cfg-pend.test", "ver", "configurar"); // siembra UNA custodia
        var c = Cliente(conf, inst, hoy);
        var codigo = Codigo("PND");
        var r = await Plataforma(PlataformaPropone).PostAsJsonAsync("/plataforma/planillas/parametros", Monto(codigo, "1.00", "2043-01-01", norma: "Decreto"));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var nacional = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var p = await Pendientes(c);
        foreach (var codigoItem in new[] { "tipo_institucion", "periodo_aguinaldo", "frecuencia_pago", "custodios" })
            Assert.Contains(p, x => x.Codigo == codigoItem);
        Assert.Contains(p, x => x.Codigo == "parametro_nacional" && x.Referencia == codigo);
        Assert.All(p, x => Assert.False(string.IsNullOrWhiteSpace(x.Mensaje)));

        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/planillas/configuracion", new { tipoInstitucion = "Autonoma" })).StatusCode);
        p = await Pendientes(c);
        Assert.DoesNotContain(p, x => x.Codigo == "tipo_institucion");
        Assert.Contains(p, x => x.Codigo == "periodo_aguinaldo"); // propuesto por el paquete, aun sin validar

        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/planillas/configuracion",
            new { aguinaldoMesInicio = 12, frecuenciaPago = "Quincenal" })).StatusCode);
        await d.Custodio(inst, "cust2@cfg-pend.test");
        Assert.Equal(HttpStatusCode.OK,
            (await Plataforma(PlataformaAprueba).PostAsync($"/plataforma/planillas/parametros/{nacional}/aprobar", null)).StatusCode);

        p = await Pendientes(c);
        foreach (var codigoItem in new[] { "tipo_institucion", "periodo_aguinaldo", "frecuencia_pago", "custodios" })
            Assert.DoesNotContain(p, x => x.Codigo == codigoItem);
        Assert.DoesNotContain(p, x => x.Referencia == codigo);
    }

    [Fact]
    public async Task Otra_institucion_recibe_404_por_id_ajeno()
    {
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-ajena-a");
        var otra = await InstitucionActiva(d, "cfg-ajena-b");
        var codigo = Codigo("AJN");
        var e = await Proponer(Cliente(await d.UsuarioPlanilla(inst, "prop@cfg-ajena-a.test", "ver", "configurar"), inst),
            Monto(codigo, "150.00", "2040-01-01"));

        var intruso = Cliente(await d.UsuarioPlanilla(otra, "rev@cfg-ajena-b.test", "ver", "configurar", "revisar"), otra);
        Assert.Equal(HttpStatusCode.NotFound, (await intruso.PostAsync($"/planillas/parametros/{e.Id}/aprobar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruso.PostAsync($"/planillas/parametros/{e.Id}/rechazar", null)).StatusCode);
        Assert.Empty(await Listar(intruso, codigo));
        // Configuracion: la otra institucion no ve la de esta.
        Assert.Equal(HttpStatusCode.OK, (await Cliente(await d.UsuarioPlanilla(inst, "conf@cfg-ajena-a.test", "ver", "configurar"), inst)
            .PutAsJsonAsync("/planillas/configuracion", new { tipoInstitucion = "Municipalidad" })).StatusCode);
        Assert.Null((await intruso.GetFromJsonAsync<ConfiguracionDto>("/planillas/configuracion"))!.TipoInstitucion);

        var revisa = Cliente(await d.UsuarioPlanilla(inst, "rev@cfg-ajena-a.test", "ver", "revisar"), inst);
        Assert.Equal("Propuesto", (await Listar(revisa, codigo)).Single().Estado);
    }

    [Fact]
    public async Task Configurar_requiere_planilla_configurar_y_aprobar_requiere_planilla_revisar()
    {
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-perm");
        var soloVer = Cliente(await d.UsuarioPlanilla(inst, "ver@cfg-perm.test", "ver"), inst);
        var conf = Cliente(await d.UsuarioPlanilla(inst, "conf@cfg-perm.test", "ver", "configurar"), inst);
        var rev = Cliente(await d.UsuarioPlanilla(inst, "rev@cfg-perm.test", "ver", "revisar"), inst);
        var admin = Cliente(await d.Usuario(inst, "adm@cfg-perm.test", admin: true), inst);
        var codigo = Codigo("PRM");

        // Lectura con planilla.ver; escritura no.
        Assert.Equal(HttpStatusCode.OK, (await soloVer.GetAsync("/planillas/configuracion")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await soloVer.GetAsync("/planillas/configuracion/pendientes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await soloVer.GetAsync("/planillas/parametros")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.PutAsJsonAsync("/planillas/configuracion", new { tipoInstitucion = "Autonoma" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.PostAsJsonAsync("/planillas/parametros", Monto(codigo, "1.00", "2040-01-01"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rev.PutAsJsonAsync("/planillas/configuracion", new { tipoInstitucion = "Autonoma" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rev.PostAsJsonAsync("/planillas/parametros", Monto(codigo, "1.00", "2040-01-01"))).StatusCode);
        // La administracion de la institucion no tiene bypass.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync("/planillas/configuracion", new { tipoInstitucion = "Autonoma" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/planillas/configuracion")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await conf.PutAsJsonAsync("/planillas/configuracion", new { tipoInstitucion = "Autonoma" })).StatusCode);
        var e = await Proponer(conf, Monto(codigo, "1.00", "2040-01-01"));
        var otra = await Proponer(conf, Monto(codigo, "2.00", "2041-01-01"));

        foreach (var cliente in new[] { soloVer, conf })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.PostAsync($"/planillas/parametros/{e.Id}/aprobar", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.PostAsync($"/planillas/parametros/{e.Id}/rechazar", null)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync($"/planillas/parametros/{e.Id}/aprobar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync($"/planillas/parametros/{otra.Id}/rechazar", null)).StatusCode);
        var estados = (await Listar(conf, codigo)).ToDictionary(x => x.Id, x => x.Estado);
        Assert.Equal(("Aprobado", "Rechazado"), (estados[e.Id], estados[otra.Id]));
    }

    private static async Task<VigenteDto?> VigenteEn(HttpClient c, string codigo, string fecha) =>
        (await c.GetFromJsonAsync<List<VigenteDto>>($"/planillas/parametros/vigentes?fecha={fecha}"))!.SingleOrDefault(x => x.Codigo == codigo);

    [Fact]
    public async Task Vigentes_da_valor_y_origen_por_codigo_con_la_excepcion_sobre_el_nacional()
    {
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-vig");
        var otra = await InstitucionActiva(d, "cfg-vig-otra");
        var codigo = Codigo("VIG");
        var tasa = Codigo("VGT");
        await NacionalAprobado(Monto(codigo, "100.00", "2045-01-01", norma: "Decreto nacional"));
        await NacionalAprobado(new { codigo = tasa, tipo = "Tasa", valor = new { tasa = "0.0433" }, vigenteDesde = "2045-01-01", vigenteHasta = (string?)null, norma = "Ley IVM" });

        var c = Cliente(await d.UsuarioPlanilla(inst, "prop@cfg-vig.test", "ver", "configurar"), inst);
        var rev = Cliente(await d.UsuarioPlanilla(inst, "rev@cfg-vig.test", "ver", "revisar"), inst);
        var ajeno = Cliente(await d.UsuarioPlanilla(otra, "ver@cfg-vig-otra.test", "ver"), otra);

        // Solo el nacional: origen Nacional, valor como texto exacto.
        var v = (await VigenteEn(c, codigo, "2045-04-01"))!;
        Assert.Equal(("Nacional", "Monto", "100.00", "Decreto nacional", false),
            (v.Origen, v.Tipo, v.Valor.GetProperty("monto").GetString(), v.Norma, v.RequiereRevision));
        Assert.Equal("0.0433", (await VigenteEn(c, tasa, "2045-04-01"))!.Valor.GetProperty("tasa").GetString());

        // Excepcion propuesta (pendiente): no cuenta.
        var e = await Proponer(c, Monto(codigo, "150.00", "2045-03-01", "2045-07-01"));
        Assert.Equal("Nacional", (await VigenteEn(c, codigo, "2045-04-01"))!.Origen);

        // Aprobada: prevalece mientras rige; al vencer vuelve el nacional.
        Assert.Equal(HttpStatusCode.OK, (await rev.PostAsync($"/planillas/parametros/{e.Id}/aprobar", null)).StatusCode);
        v = (await VigenteEn(c, codigo, "2045-04-01"))!;
        Assert.Equal(("Institucion", "150.00", (DateOnly?)new DateOnly(2045, 7, 1), "Convencion colectiva art. 10"),
            (v.Origen, v.Valor.GetProperty("monto").GetString(), v.VigenteHasta, v.Norma));
        Assert.Equal(("Nacional", "100.00"), ((await VigenteEn(c, codigo, "2045-07-01"))!.Origen,
            (await VigenteEn(c, codigo, "2045-07-01"))!.Valor.GetProperty("monto").GetString()));
        Assert.Equal("Nacional", (await VigenteEn(c, codigo, "2045-02-28"))!.Origen);
        Assert.Null(await VigenteEn(c, codigo, "2044-12-31"));

        // Otra institucion nunca ve la excepcion de esta.
        v = (await VigenteEn(ajeno, codigo, "2045-04-01"))!;
        Assert.Equal(("Nacional", "100.00"), (v.Origen, v.Valor.GetProperty("monto").GetString()));
    }

    [Fact]
    public async Task Vigentes_requiere_planilla_ver_confirmado_sin_bypass_de_administracion()
    {
        var d = new DatosTenant(pg);
        var inst = await InstitucionActiva(d, "cfg-vig-perm");
        var admin = Cliente(await d.Usuario(inst, "adm@cfg-vig-perm.test", admin: true), inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/planillas/parametros/vigentes")).StatusCode);
        var ver = Cliente(await d.UsuarioPlanilla(inst, "ver@cfg-vig-perm.test", "ver"), inst);
        Assert.Equal(HttpStatusCode.OK, (await ver.GetAsync("/planillas/parametros/vigentes")).StatusCode);
    }
}
