using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 32: API de escalas salariales. Arma y envia quien tiene planilla.configurar; aprueba o rechaza OTRA persona con
/// planilla.revisar y step-up (clave). Cada prueba usa su propia institucion para no chocar con la regla de una escala abierta.
/// </summary>
public class EscalasApiTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Cod(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private sealed record Mundo(DatosTenant D, long Inst, HttpClient Arma, HttpClient Revisa, HttpClient Ambos, HttpClient Ambos2, HttpClient SoloVer);

    private async Task<Mundo> Armar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        await using (var db = d.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
        async Task<HttpClient> U(string nombre, params string[] acciones) =>
            d.Cliente(await d.UsuarioPlanilla(inst, $"{nombre}@{codigo}.test", acciones), inst);
        return new Mundo(d, inst, await U("arma", "ver", "configurar"), await U("revisa", "ver", "revisar"),
            await U("ambos", "ver", "configurar", "revisar"), await U("ambos2", "ver", "configurar", "revisar"), await U("solover", "ver"));
    }

    private async Task<object?> Admin(string sql, params (string, object?)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return await cmd.ExecuteScalarAsync();
    }

    private async Task<(long Id, string Codigo)> Cat(long inst, string tipo, decimal? basem, decimal? global = null)
    {
        var codigo = Cod("CAT");
        var id = (long)(await Admin(@"INSERT INTO categoria_salarial (institucion_id, codigo_categoria, tipo, salario_base, monto_global, vigente_desde, activo, profesional)
            VALUES (@i, @c, @t, @b, @g, '2020-01-01', true, false) RETURNING id",
            ("i", inst), ("c", codigo), ("t", tipo), ("b", basem), ("g", global)))!;
        return (id, codigo);
    }

    /// <summary>Escala Aprobada sembrada por BD (triggers apagados solo en esta sesion), con una linea opcional.</summary>
    private async Task<long> SembrarAprobada(Mundo m, int numero, string fecha, long? categoria = null, decimal monto = 100m)
    {
        var d = m.D;
        var u1 = await d.Usuario(m.Inst, $"s1{Guid.NewGuid():N}@e.test", true);
        var u2 = await d.Usuario(m.Inst, $"s2{Guid.NewGuid():N}@e.test", true);
        var u3 = await d.Usuario(m.Inst, $"s3{Guid.NewGuid():N}@e.test", true);
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
        await using var c1 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial
            (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, creada_por, creada_en, enviada_por, enviada_en, resuelta_por, resuelta_en)
            VALUES (@i, @n, 'Aprobada', @f::date, false, @c, now(), @v, now(), @r, now()) RETURNING id", cn);
        c1.Parameters.AddWithValue("i", m.Inst); c1.Parameters.AddWithValue("n", numero); c1.Parameters.AddWithValue("f", fecha);
        c1.Parameters.AddWithValue("c", u1); c1.Parameters.AddWithValue("v", u2); c1.Parameters.AddWithValue("r", u3);
        var id = (long)(await c1.ExecuteScalarAsync())!;
        if (categoria is { } cat)
        {
            await using var c2 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial_linea
                (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, monto_base, ajustada_a_mano) VALUES (@i,@e,@c,false,'BaseMasPluses',@m,false)", cn);
            c2.Parameters.AddWithValue("i", m.Inst); c2.Parameters.AddWithValue("e", id); c2.Parameters.AddWithValue("c", cat); c2.Parameters.AddWithValue("m", monto);
            await c2.ExecuteNonQueryAsync();
        }
        return id;
    }

    private static object Cuerpo(string? fecha, bool global = false, string? tp = null, decimal? vp = null, string? tn = null, decimal? vn = null) => new
    {
        fechaAplicacion = fecha, aplicaSalarioGlobal = global, tipoProfesional = tp, valorProfesional = vp,
        tipoNoProfesional = tn, valorNoProfesional = vn, resolucion = (string?)null, observacion = (string?)null,
    };

    private static async Task<JsonElement> Json(HttpResponseMessage r, HttpStatusCode esperado)
    {
        var txt = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode} {txt}");
        return txt.Length == 0 ? default : JsonDocument.Parse(txt).RootElement.Clone();
    }

    private static async Task<long> Crear(HttpClient c, string? fecha, object? cuerpo = null)
    {
        var e = await Json(await c.PostAsJsonAsync("/planillas/escalas", cuerpo ?? Cuerpo(fecha)), HttpStatusCode.Created);
        Assert.Equal("Borrador", e.GetProperty("estado").GetString());
        return e.GetProperty("id").GetInt64();
    }

    private static Task<HttpResponseMessage> Enviar(HttpClient c, long id) => c.PostAsync($"/planillas/escalas/{id}/enviar", null);
    private static Task<HttpResponseMessage> Aprobar(HttpClient c, long id) => c.PostAprobarAsync($"/planillas/escalas/{id}/aprobar");

    private static async Task<string> Codigo(HttpResponseMessage r, HttpStatusCode esperado) =>
        (await Json(r, esperado)).GetProperty("codigo").GetString()!;

    private async Task<List<string>> Acciones(long inst, long escala)
    {
        await using var db = new DatosTenant(pg).Admin();
        return await db.Bitacora.AsNoTracking()
            .Where(b => b.InstitucionId == inst && b.Entidad == "escala_salarial" && b.EntidadId == escala.ToString())
            .Where(b => b.Accion.StartsWith("escala_salarial_")).OrderBy(b => b.Id).Select(b => b.Accion).ToListAsync();
    }

    private static DateOnly HoyCR() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

    [Fact]
    public async Task Ciclo_completo_arma_envia_y_otra_persona_aprueba()
    {
        var m = await Armar("esc-ciclo");
        var (cat, codigo) = await Cat(m.Inst, "BaseMasPluses", 500000m);

        var id = await Crear(m.Arma, "2027-01-01");
        var detalle = await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK);
        var linea = Assert.Single(detalle.GetProperty("lineas").EnumerateArray());
        Assert.Equal(codigo, linea.GetProperty("codigo").GetString());
        Assert.Equal(500000m, linea.GetProperty("montoBase").GetDecimal());

        Assert.Equal("PorAprobar", (await Json(await Enviar(m.Arma, id), HttpStatusCode.OK)).GetProperty("estado").GetString());
        var aprobada = await Json(await Aprobar(m.Revisa, id), HttpStatusCode.OK);
        Assert.Equal("Aprobada", aprobada.GetProperty("estado").GetString());

        var vigente = await Json(await m.Revisa.GetAsync("/planillas/escalas/vigente?fecha=2027-06-01"), HttpStatusCode.OK);
        var fila = Assert.Single(vigente.EnumerateArray());
        Assert.Equal(cat, fila.GetProperty("categoriaSalarialId").GetInt64());
        Assert.Equal(codigo, fila.GetProperty("codigo").GetString());
        Assert.Equal(500000m, fila.GetProperty("monto").GetDecimal());
        Assert.Equal(1, fila.GetProperty("escalaNumero").GetInt32());
        Assert.Empty((await Json(await m.Revisa.GetAsync("/planillas/escalas/vigente?fecha=2026-06-01"), HttpStatusCode.OK)).EnumerateArray());

        var lista = await Json(await m.Arma.GetAsync("/planillas/escalas"), HttpStatusCode.OK);
        var res = Assert.Single(lista.EnumerateArray());
        Assert.Equal(1, res.GetProperty("lineas").GetInt32());
        Assert.Equal("Aprobada", res.GetProperty("estado").GetString());

        Assert.Equal(["escala_salarial_creada", "escala_salarial_enviada", "escala_salarial_aprobada"], await Acciones(m.Inst, id));
    }

    [Fact]
    public async Task Aprobar_sin_step_up_responde_400_step_up_requerido()
    {
        var m = await Armar("esc-sup");
        await Cat(m.Inst, "BaseMasPluses", 100m);
        var id = await Crear(m.Arma, "2027-01-01");
        await Json(await Enviar(m.Arma, id), HttpStatusCode.OK);

        var r = await m.Revisa.PostAsync($"/planillas/escalas/{id}/aprobar", null);
        var p = await Json(r, HttpStatusCode.BadRequest);
        Assert.Equal("step_up_requerido", p.GetProperty("title").GetString());
        var clave = await m.Revisa.PostAprobarAsync($"/planillas/escalas/{id}/aprobar", "clave-equivocada");
        Assert.Equal(HttpStatusCode.BadRequest, clave.StatusCode);
        Assert.Equal("PorAprobar", (await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Quien_armo_no_aprueba()
    {
        var m = await Armar("esc-misma");
        await Cat(m.Inst, "BaseMasPluses", 100m);

        var id = await Crear(m.Ambos, "2027-01-01");
        await Json(await Enviar(m.Ambos, id), HttpStatusCode.OK);
        Assert.Equal("misma_persona", await Codigo(await Aprobar(m.Ambos, id), HttpStatusCode.Forbidden));
        Assert.Equal("misma_persona", await Codigo(await m.Ambos.PostAprobarJsonAsync($"/planillas/escalas/{id}/rechazar", new { motivo = "x" }), HttpStatusCode.Forbidden));
        await Json(await m.Ambos.PostAsync($"/planillas/escalas/{id}/anular", null), HttpStatusCode.OK);

        // Armo uno y la envio otro: tampoco aprueba quien solo envio.
        var id2 = await Crear(m.Arma, "2027-01-01");
        await Json(await Enviar(m.Ambos2, id2), HttpStatusCode.OK);
        Assert.Equal("misma_persona", await Codigo(await Aprobar(m.Ambos2, id2), HttpStatusCode.Forbidden));
        Assert.Equal("PorAprobar", (await Json(await m.Arma.GetAsync($"/planillas/escalas/{id2}"), HttpStatusCode.OK)).GetProperty("estado").GetString());
        // Una tercera persona con planilla.revisar si puede.
        Assert.Equal("Aprobada", (await Json(await Aprobar(m.Revisa, id2), HttpStatusCode.OK)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Los_permisos_separan_ver_armar_y_aprobar()
    {
        var m = await Armar("esc-perm");
        await Cat(m.Inst, "BaseMasPluses", 100m);

        Assert.Equal(HttpStatusCode.Forbidden, (await m.SoloVer.GetAsync("/planillas/escalas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.SoloVer.GetAsync("/planillas/escalas/vigente")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Arma.GetAsync("/planillas/escalas")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Revisa.GetAsync("/planillas/escalas")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await m.Revisa.PostAsJsonAsync("/planillas/escalas", Cuerpo("2027-01-01"))).StatusCode);
        var id = await Crear(m.Arma, "2027-01-01");
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(m.Revisa, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Revisa.PostAsync($"/planillas/escalas/{id}/anular", null)).StatusCode);
        await Json(await Enviar(m.Arma, id), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Forbidden, (await Aprobar(m.Arma, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Arma.PostAprobarJsonAsync($"/planillas/escalas/{id}/rechazar", new { motivo = "x" })).StatusCode);
    }

    [Fact]
    public async Task Enviar_con_linea_sin_monto_responde_linea_sin_monto_y_nombra_las_categorias()
    {
        var m = await Armar("esc-sinmonto");
        var (sinBase, codSinBase) = await Cat(m.Inst, "BaseMasPluses", null);
        var (sinGlobal, codSinGlobal) = await Cat(m.Inst, "Global", 100m, null);
        var (bien, codBien) = await Cat(m.Inst, "BaseMasPluses", 100m);

        var id = await Crear(m.Arma, "2027-01-01");
        var r = await Json(await Enviar(m.Arma, id), HttpStatusCode.Conflict);
        Assert.Equal("linea_sin_monto", r.GetProperty("codigo").GetString());
        var msg = r.GetProperty("mensaje").GetString()!;
        Assert.Contains(codSinBase, msg);
        Assert.Contains(codSinGlobal, msg);
        Assert.DoesNotContain(codBien, msg);

        // Se corrigen a mano y entonces si se envia.
        var detalle = await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK);
        long Linea(long cat) => detalle.GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("categoriaSalarialId").GetInt64() == cat).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{Linea(sinBase)}", new { montoBase = 0m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{Linea(sinGlobal)}", new { montoBase = 100m })).StatusCode);
        var ajustada = await Json(await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{Linea(sinBase)}", new { montoBase = 250.456m }), HttpStatusCode.OK);
        var l1 = ajustada.GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("categoriaSalarialId").GetInt64() == sinBase);
        Assert.Equal(250.46m, l1.GetProperty("montoBase").GetDecimal());
        Assert.True(l1.GetProperty("ajustadaAMano").GetBoolean());
        await Json(await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{Linea(sinGlobal)}", new { montoBase = 100m, montoGlobal = 900m }), HttpStatusCode.OK);
        await Json(await Enviar(m.Arma, id), HttpStatusCode.OK);
        Assert.Contains("escala_salarial_linea_ajustada", await Acciones(m.Inst, id));
    }

    private static JsonElement Linea(JsonElement detalle, long cat) =>
        detalle.GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("categoriaSalarialId").GetInt64() == cat);

    [Fact]
    public async Task Ajustar_linea_compuesta_admite_global_opcional()
    {
        var m = await Armar("esc-gopc");
        var (cat, _) = await Cat(m.Inst, "BaseMasPluses", 800000m);
        var id = await Crear(m.Arma, "2027-01-01");
        var detalle = await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK);
        var linea = Linea(detalle, cat).GetProperty("id").GetInt64();
        var url = $"/planillas/escalas/{id}/lineas/{linea}";

        var sin = await Json(await m.Arma.PutAsJsonAsync(url, new { montoBase = 840000m, montoGlobal = (decimal?)null }), HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, Linea(sin, cat).GetProperty("montoGlobal").ValueKind);

        var cero = await Json(await m.Arma.PutAsJsonAsync(url, new { montoBase = 840000m, montoGlobal = 0m }), HttpStatusCode.BadRequest);
        Assert.True(cero.GetProperty("errors").TryGetProperty("montoGlobal", out _));

        var con = await Json(await m.Arma.PutAsJsonAsync(url, new { montoBase = 840000m, montoGlobal = 1100000m }), HttpStatusCode.OK);
        Assert.Equal(1100000m, Linea(con, cat).GetProperty("montoGlobal").GetDecimal());
    }

    private async Task<(long Cat, string Codigo)> CompuestaConPersona(Mundo m, string codigoInst)
    {
        var e = new SemillaInsumos.Entorno(m.D, m.Inst, codigoInst, 0, 0, 0, m.Arma);
        var p = await new SemillaInsumos(pg).Persona(e, new SemillaInsumos.Opciones(ConPerfil: false, ConCuenta: false));
        var codigo = (string)(await Admin("SELECT codigo_categoria FROM categoria_salarial WHERE id = @i", ("i", p.CategoriaId!.Value)))!;
        return (p.CategoriaId!.Value, codigo);
    }

    [Fact]
    public async Task Enviar_con_salario_global_exige_global_en_categorias_con_personas()
    {
        var m = await Armar("esc-gexig");
        var (conPersona, codigo) = await CompuestaConPersona(m, "esc-gexig");
        var (_, codSin) = await Cat(m.Inst, "BaseMasPluses", 100m);

        var id = await Crear(m.Arma, "2027-03-01", Cuerpo("2027-03-01", global: true));
        var r = await Json(await Enviar(m.Arma, id), HttpStatusCode.Conflict);
        Assert.Equal("categorias_sin_monto_global", r.GetProperty("codigo").GetString());
        var msg = r.GetProperty("mensaje").GetString()!;
        Assert.Contains(codigo, msg);
        Assert.DoesNotContain(codSin, msg);

        var detalle = await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK);
        var linea = Linea(detalle, conPersona);
        await Json(await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{linea.GetProperty("id").GetInt64()}",
            new { montoBase = linea.GetProperty("montoBase").GetDecimal(), montoGlobal = 900000m }), HttpStatusCode.OK);
        await Json(await Enviar(m.Arma, id), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Aprobar_repite_la_validacion_del_global()
    {
        var m = await Armar("esc-gaprob");
        var (cat, codigo) = await Cat(m.Inst, "BaseMasPluses", 100m);
        var id = await Crear(m.Arma, "2027-03-01", Cuerpo("2027-03-01", global: true));
        await Json(await Enviar(m.Arma, id), HttpStatusCode.OK);

        // Se nombra a una persona en esa categoria despues de enviar.
        var e = new SemillaInsumos.Entorno(m.D, m.Inst, "esc-gaprob", 0, 0, 0, m.Arma);
        var p = await new SemillaInsumos(pg).Persona(e, new SemillaInsumos.Opciones(ConPerfil: false, ConCuenta: false));
        await Admin("UPDATE plaza SET categoria_salarial_id = @c WHERE id = @p", ("c", cat), ("p", p.PlazaId!.Value));

        var r = await Json(await Aprobar(m.Revisa, id), HttpStatusCode.Conflict);
        Assert.Equal("categorias_sin_monto_global", r.GetProperty("codigo").GetString());
        Assert.Contains(codigo, r.GetProperty("mensaje").GetString()!);
        Assert.Equal("PorAprobar", (await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Lineas_escala_devuelve_los_dos_montos()
    {
        var m = await Armar("esc-lineas");
        var (cat, _) = await Cat(m.Inst, "BaseMasPluses", 800000m, 1000000m);
        var escala = await SembrarAprobada(m, 2, "2027-02-01", cat, 840000m);
        await using (var cn = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await cn.OpenAsync();
            await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
            await using var up = new NpgsqlCommand("UPDATE planilla.escala_salarial_linea SET monto_global = 1050000 WHERE escala_id = @e", cn);
            up.Parameters.AddWithValue("e", escala);
            await up.ExecuteNonQueryAsync();
        }

        await using var app = new FabricaApi(pg.CadenaApp);
        using var scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(m.Inst);
        var lineas = scope.ServiceProvider.GetRequiredService<ILineasEscala>();
        var v = await lineas.VigenteAsync(m.Inst, cat, new DateOnly(2027, 6, 1), default);
        Assert.NotNull(v);
        Assert.Equal((840000m, 1050000m, 2), (v.MontoBase, v.MontoGlobal, v.EscalaNumero));
        Assert.Equal(escala, v.EscalaId);
        Assert.Equal(1050000m, (await lineas.DeEscalaAsync(m.Inst, escala, cat, default))!.MontoGlobal);
        Assert.Null(await lineas.VigenteAsync(m.Inst, cat, new DateOnly(2027, 1, 1), default));
        Assert.Equal(new DateOnly(2027, 2, 1), await lineas.PrimeraAplicacionAsync(m.Inst, default));
        var monto = await scope.ServiceProvider.GetRequiredService<IEscalaSalarial>().MontoAprobadoAsync(m.Inst, cat, new DateOnly(2027, 6, 1), default);
        Assert.Equal(840000m, monto!.Monto);
    }

    /// <summary>
    /// Fuente de insumos que, cuando EnviarAsync la consulta (despues de leer la escala sin bloqueo y antes de abrir la transaccion
    /// con FOR UPDATE), cambia la fecha de aplicacion de la escala: reproduce sin esperas una edicion concurrente.
    /// </summary>
    private sealed class FuenteQueEditaLaEscala(string cadenaAdmin, long escalaId) : IFuenteInsumos
    {
        public async Task<IReadOnlyList<NombramientoInsumo>> NombramientosVigentesAsync(long inst, DateOnly fecha, CancellationToken ct)
        {
            await using var cn = new NpgsqlConnection(cadenaAdmin);
            await cn.OpenAsync(ct);
            await using var up = new NpgsqlCommand(
                "UPDATE planilla.escala_salarial SET fecha_aplicacion = fecha_aplicacion + 1 WHERE id = @e", cn);
            up.Parameters.AddWithValue("e", escalaId);
            await up.ExecuteNonQueryAsync(ct);
            return [];
        }

        public Task<IReadOnlyList<NombramientoInsumo>> NombramientosEnRangoAsync(long inst, DateOnly desde, DateOnly hasta, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<NombramientoInsumo>>([]);
    }

    [Fact]
    public async Task Enviar_con_la_escala_editada_en_medio_responde_escala_modificada()
    {
        var m = await Armar("esc-modif");
        var id = await Crear(m.Arma, "2027-03-01", Cuerpo("2027-03-01", global: true));
        var arma = await m.D.UsuarioPlanilla(m.Inst, $"arma2@esc-modif-{Guid.NewGuid():N}.test", "ver", "configurar");

        await using var f = new FabricaApi(pg.CadenaApp);
        await using var conEdicion = f.WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
            sv.AddScoped<IFuenteInsumos>(_ => new FuenteQueEditaLaEscala(pg.CadenaAdmin, id))));
        var c = conEdicion.CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", arma.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", m.Inst.ToString());

        Assert.Equal("escala_modificada", await Codigo(await Enviar(c, id), HttpStatusCode.Conflict));
        var detalle = await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK);
        Assert.Equal("Borrador", detalle.GetProperty("estado").GetString());
        Assert.Equal("2027-03-02", detalle.GetProperty("fechaAplicacion").GetString());
        Assert.DoesNotContain("escala_salarial_enviada", await Acciones(m.Inst, id));
    }

    [Fact]
    public async Task Fecha_no_posterior_se_rechaza_al_enviar_y_al_aprobar()
    {
        var m = await Armar("esc-fecha");
        var (cat, _) = await Cat(m.Inst, "BaseMasPluses", 100m);
        await SembrarAprobada(m, 1, "2027-01-01", cat, 100m);

        var igual = await Crear(m.Arma, "2027-01-01");
        Assert.Equal("fecha_no_posterior", await Codigo(await Enviar(m.Arma, igual), HttpStatusCode.Conflict));
        await Json(await m.Arma.PostAsync($"/planillas/escalas/{igual}/anular", null), HttpStatusCode.OK);

        var id = await Crear(m.Arma, "2027-06-01");
        await Json(await Enviar(m.Arma, id), HttpStatusCode.OK);
        await SembrarAprobada(m, 9, "2027-06-01", cat, 120m);
        Assert.Equal("fecha_no_posterior", await Codigo(await Aprobar(m.Revisa, id), HttpStatusCode.Conflict));
        Assert.Equal("PorAprobar", (await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Enviada_no_se_edita()
    {
        var m = await Armar("esc-inmut");
        await Cat(m.Inst, "BaseMasPluses", 100m);
        var id = await Crear(m.Arma, "2027-01-01");
        var linea = (await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK)).GetProperty("lineas")[0].GetProperty("id").GetInt64();
        await Json(await Enviar(m.Arma, id), HttpStatusCode.OK);

        Assert.Equal("escala_inmutable", await Codigo(await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}", Cuerpo("2027-02-01")), HttpStatusCode.Conflict));
        Assert.Equal("escala_inmutable", await Codigo(await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{linea}", new { montoBase = 5m }), HttpStatusCode.Conflict));
        Assert.Equal("escala_no_borrador", await Codigo(await Enviar(m.Arma, id), HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Editar_encabezado_en_borrador_recalcula_y_la_linea_retirada_no_forma_parte()
    {
        var m = await Armar("esc-edit");
        var (a, _) = await Cat(m.Inst, "BaseMasPluses", 100m);
        var (b, _) = await Cat(m.Inst, "BaseMasPluses", 200m);
        var id = await Crear(m.Arma, "2027-01-01");

        var editada = await Json(await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}", Cuerpo("2027-03-01")), HttpStatusCode.OK);
        Assert.Equal("2027-03-01", editada.GetProperty("fechaAplicacion").GetString());
        Assert.Contains("escala_salarial_editada", await Acciones(m.Inst, id));

        // Una linea retirada (la categoria dejo de entrar) no se lista, no se ajusta y no cuenta al enviar.
        var lineaB = editada.GetProperty("lineas").EnumerateArray().Single(l => l.GetProperty("categoriaSalarialId").GetInt64() == b).GetProperty("id").GetInt64();
        await Admin("UPDATE planilla.escala_salarial_linea SET retirada_en = now(), monto_base = NULL WHERE id = @l", ("l", lineaB));
        var sin = await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK);
        Assert.Equal(a, Assert.Single(sin.GetProperty("lineas").EnumerateArray()).GetProperty("categoriaSalarialId").GetInt64());
        Assert.Equal(1, Assert.Single((await Json(await m.Arma.GetAsync("/planillas/escalas"), HttpStatusCode.OK)).EnumerateArray()).GetProperty("lineas").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{lineaB}", new { montoBase = 5m })).StatusCode);
        await Json(await Enviar(m.Arma, id), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Anular_y_rechazar()
    {
        var m = await Armar("esc-anul");
        await Cat(m.Inst, "BaseMasPluses", 100m);

        var borrador = await Crear(m.Arma, "2027-01-01");
        Assert.Equal("escala_abierta", await Codigo(await m.Arma.PostAsJsonAsync("/planillas/escalas", Cuerpo("2027-02-01")), HttpStatusCode.Conflict));
        Assert.Equal("Anulada", (await Json(await m.Arma.PostAsync($"/planillas/escalas/{borrador}/anular", null), HttpStatusCode.OK)).GetProperty("estado").GetString());
        Assert.Equal("escala_inmutable", await Codigo(await m.Arma.PostAsync($"/planillas/escalas/{borrador}/anular", null), HttpStatusCode.Conflict));

        var porAprobar = await Crear(m.Arma, "2027-01-01");
        await Json(await Enviar(m.Arma, porAprobar), HttpStatusCode.OK);
        Assert.Equal("Anulada", (await Json(await m.Arma.PostAsync($"/planillas/escalas/{porAprobar}/anular", null), HttpStatusCode.OK)).GetProperty("estado").GetString());

        var rechazable = await Crear(m.Arma, "2027-01-01");
        await Json(await Enviar(m.Arma, rechazable), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Revisa.PostAprobarJsonAsync($"/planillas/escalas/{rechazable}/rechazar", new { motivo = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Revisa.PostAprobarAsync($"/planillas/escalas/{rechazable}/rechazar")).StatusCode);
        var sinStepUp = await m.Revisa.PostAsJsonAsync($"/planillas/escalas/{rechazable}/rechazar", new { motivo = "No procede" });
        Assert.Equal("step_up_requerido", (await Json(sinStepUp, HttpStatusCode.BadRequest)).GetProperty("title").GetString());
        var r = await Json(await m.Revisa.PostAprobarJsonAsync($"/planillas/escalas/{rechazable}/rechazar", new { motivo = "No procede" }), HttpStatusCode.OK);
        Assert.Equal("Rechazada", r.GetProperty("estado").GetString());
        Assert.Equal("No procede", r.GetProperty("motivoRechazo").GetString());
        Assert.Equal("escala_no_pendiente", await Codigo(await Aprobar(m.Revisa, rechazable), HttpStatusCode.Conflict));
        Assert.Contains("escala_salarial_rechazada", await Acciones(m.Inst, rechazable));
        Assert.Contains("escala_salarial_anulada", await Acciones(m.Inst, porAprobar));

        // Ya no hay escala abierta: se puede armar otra.
        await Crear(m.Arma, "2027-01-01");
    }

    [Fact]
    public async Task Aprobar_con_fecha_alcanzada_copia_al_catalogo_y_con_fecha_futura_no()
    {
        var m = await Armar("esc-copia");
        var (cat, _) = await Cat(m.Inst, "BaseMasPluses", 100m);
        var id = await Crear(m.Arma, HoyCR().ToString("yyyy-MM-dd"));
        var linea = (await Json(await m.Arma.GetAsync($"/planillas/escalas/{id}"), HttpStatusCode.OK)).GetProperty("lineas")[0].GetProperty("id").GetInt64();
        await Json(await m.Arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{linea}", new { montoBase = 250m }), HttpStatusCode.OK);
        await Json(await Enviar(m.Arma, id), HttpStatusCode.OK);
        Assert.Equal(100m, (decimal)(await Admin("SELECT salario_base FROM categoria_salarial WHERE id = @c", ("c", cat)))!);
        await Json(await Aprobar(m.Revisa, id), HttpStatusCode.OK);
        Assert.Equal(250m, (decimal)(await Admin("SELECT salario_base FROM categoria_salarial WHERE id = @c", ("c", cat)))!);
        Assert.Equal("Escala 1", (string)(await Admin("SELECT resolucion_escala FROM categoria_salarial WHERE id = @c", ("c", cat)))!);

        var f = await Armar("esc-futura");
        var (cat2, _) = await Cat(f.Inst, "BaseMasPluses", 100m);
        var id2 = await Crear(f.Arma, "2099-01-01");
        var linea2 = (await Json(await f.Arma.GetAsync($"/planillas/escalas/{id2}"), HttpStatusCode.OK)).GetProperty("lineas")[0].GetProperty("id").GetInt64();
        await Json(await f.Arma.PutAsJsonAsync($"/planillas/escalas/{id2}/lineas/{linea2}", new { montoBase = 250m }), HttpStatusCode.OK);
        await Json(await Enviar(f.Arma, id2), HttpStatusCode.OK);
        await Json(await Aprobar(f.Revisa, id2), HttpStatusCode.OK);
        Assert.Equal(100m, (decimal)(await Admin("SELECT salario_base FROM categoria_salarial WHERE id = @c", ("c", cat2)))!);
    }

    [Fact]
    public async Task Aumento_negativo_es_validacion()
    {
        var m = await Armar("esc-neg");
        await Cat(m.Inst, "BaseMasPluses", 100m);
        var r = await m.Arma.PostAsJsonAsync("/planillas/escalas", Cuerpo("2027-01-01", false, "Porcentaje", -1m, "Porcentaje", 2m));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Arma.PostAsJsonAsync("/planillas/escalas", Cuerpo("2027-01-01", false, "Monto", 5m, "Monto", -5m))).StatusCode);
    }

    [Fact]
    public async Task Una_escala_de_otra_institucion_es_404()
    {
        var a = await Armar("esc-aisl-a");
        var b = await Armar("esc-aisl-b");
        await Cat(a.Inst, "BaseMasPluses", 100m);
        var id = await Crear(a.Arma, "2027-01-01");
        Assert.Equal(HttpStatusCode.NotFound, (await b.Arma.GetAsync($"/planillas/escalas/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Arma.PostAsync($"/planillas/escalas/{id}/anular", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(b.Arma, id)).StatusCode);
        Assert.Empty((await Json(await b.Arma.GetAsync("/planillas/escalas"), HttpStatusCode.OK)).EnumerateArray());
    }
}
