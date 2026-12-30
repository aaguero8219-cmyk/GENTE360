using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Plazas;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>
/// Inc 34 T6: lectura de la estructura salarial bajo /manual-puestos. Los montos solo viajan con planilla.ver (reservado, sin bypass
/// de administracion) y el modulo planillas activo. HTTP real; valores sembrados por SQL con el rol de la app.
/// </summary>
public class EstructuraSalarialApiTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly DatosTenant _d = new(pg);
    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

    private sealed class EscalaPorCategoria(Dictionary<long, MontoEscala> montos) : IEscalaSalarial
    {
        public Task<MontoEscala?> MontoAprobadoAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct) =>
            Task.FromResult(montos.GetValueOrDefault(categoriaSalarialId));
    }

    private sealed record Mundo(long Inst, long Cat, long Clase, long Plaza);

    private async Task<Mundo> Preparar(string codigo, bool modulo = true, TipoCategoriaSalarial tipo = TipoCategoriaSalarial.BaseMasPluses)
    {
        var inst = await _d.Institucion(codigo);
        await using var db = _d.Admin();
        await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = {0}::jsonb WHERE id = {1}", modulo ? "[\"planillas\"]" : "[]", inst);
        var cat = new CategoriaSalarial { InstitucionId = inst, CodigoCategoria = "K" + Guid.NewGuid().ToString("N")[..8], Tipo = tipo };
        db.CategoriasSalariales.Add(cat);
        await db.SaveChangesAsync();
        var clase = new ClasePuesto { InstitucionId = inst, Codigo = "CL" + Guid.NewGuid().ToString("N")[..8], Nombre = "Clase", Estrato = "Profesional", CategoriaSalarialId = cat.Id };
        db.ClasesPuesto.Add(clase);
        await db.SaveChangesAsync();
        return new Mundo(inst, cat.Id, clase.Id, await Plaza(inst, clase.Id, EstadoPlaza.Activa));
    }

    private async Task<long> Plaza(long inst, long clase, EstadoPlaza estado)
    {
        await using var db = _d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = "P-" + Guid.NewGuid().ToString("N")[..8], Clase = "C", Jornada = "TC", Condicion = Condicion.Propiedad,
            Estado = estado, FechaCreacion = DateTimeOffset.UtcNow, ClaseDePuestoId = clase,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<long> UsuarioMixto(long inst, string correo)
    {
        var id = await _d.Usuario(inst, correo, false, ("manual-puestos", "ver"), ("planilla", "ver"));
        var custodio = await _d.Custodio(inst, "custodio-" + Guid.NewGuid().ToString("N")[..12] + "@semilla.test");
        await using var db = _d.Admin();
        db.AccesosReservados.Add(new AccesoReservado
        {
            InstitucionId = inst, UsuarioId = id, Recurso = RecursosReservados.Planilla, Accion = "ver",
            Estado = EstadoAccesoReservado.Confirmado, ConfirmadoPor = custodio, ConfirmadoEn = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private HttpClient Cliente(long usuario, long inst, IEscalaSalarial? escala = null)
    {
        var fabrica = new FabricaApi(pg.CadenaApp);
        var c = (escala is null ? fabrica : fabrica.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped(_ => escala)))).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    private static IEscalaSalarial Escala(long cat, decimal monto, TipoCategoriaSalarial t = TipoCategoriaSalarial.BaseMasPluses) =>
        new EscalaPorCategoria(new() { [cat] = new MontoEscala(monto, t, new DateOnly(2020, 1, 1)) });

    private async Task<NpgsqlConnection> Conexion(long inst)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", inst.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    private static async Task<long> Escalar(NpgsqlCommand cmd) => (long)(await cmd.ExecuteScalarAsync())!;

    private async Task<long> Plus(long inst, string tipo = "Cantidad")
    {
        await using var cn = await Conexion(inst);
        await using var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, creado_por, creado_en)
              VALUES (@i, @c, 'Plus ' || @c, @t, true, 1, now()) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("c", "AP_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant());
        cmd.Parameters.AddWithValue("t", tipo);
        return await Escalar(cmd);
    }

    private async Task<long> Columna(long inst, long plus, string tipoDato, int orden = 1)
    {
        await using var cn = await Conexion(inst);
        await using var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden, retirada_en)
              VALUES (@i, @p, 'Col ' || @o, @t, @o, NULL) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("p", plus);
        cmd.Parameters.AddWithValue("t", tipoDato);
        cmd.Parameters.AddWithValue("o", orden);
        return await Escalar(cmd);
    }

    private async Task RetirarColumna(long inst, long columna)
    {
        await using var cn = await Conexion(inst);
        await using var cmd = new NpgsqlCommand("UPDATE planilla.columna_estructura_plus SET retirada_en = now() WHERE id = @c", cn);
        cmd.Parameters.AddWithValue("c", columna);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<long> Asignar(long inst, long plaza, long plus)
    {
        await using var cn = await Conexion(inst);
        await using var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_puesto (institucion_id, plaza_id, plus_id, asignado_en, observacion_asignacion)
              VALUES (@i, @z, @p, now() - interval '30 days', 'Resolucion') RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("z", plaza);
        cmd.Parameters.AddWithValue("p", plus);
        return await Escalar(cmd);
    }

    private async Task<long> Valor(long inst, long asignacion, long columna, DateOnly desde, DateOnly? hasta, decimal numero, string? modo = null)
    {
        await using var cn = await Conexion(inst);
        var cerrado = hasta is not null;
        await using var cmd = new NpgsqlCommand(
            $@"INSERT INTO planilla.valor_plus_puesto (institucion_id, plus_puesto_id, columna_id, modo, valor_numero,
                  vigente_desde, vigente_hasta, registrado_por, registrado_en, cerrado_por, cerrado_en)
              VALUES (@i, @a, @c, @m, @n, @d, @h, 1, now(), {(cerrado ? "1" : "NULL")}, {(cerrado ? "now()" : "NULL")}) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("a", asignacion);
        cmd.Parameters.AddWithValue("c", columna);
        cmd.Parameters.AddWithValue("m", (object?)modo ?? DBNull.Value);
        cmd.Parameters.AddWithValue("n", numero);
        cmd.Parameters.AddWithValue("d", desde);
        cmd.Parameters.AddWithValue("h", (object?)hasta ?? DBNull.Value);
        return await Escalar(cmd);
    }

    private async Task<(long Plus, long Asig, long Col)> PlusConValor(Mundo m, string tipoDato, decimal numero, string? modo = null, string tipo = "Cantidad")
    {
        var plus = await Plus(m.Inst, tipo);
        var col = await Columna(m.Inst, plus, tipoDato);
        var asig = await Asignar(m.Inst, m.Plaza, plus);
        await Valor(m.Inst, asig, col, Hoy.AddDays(-10), null, numero, modo);
        return (plus, asig, col);
    }

    private static string UrlClase(Mundo m) => $"/manual-puestos/clases/{m.Clase}/estructura-salarial";
    private static string UrlPuesto(long plaza) => $"/manual-puestos/puestos/{plaza}/estructura-salarial";

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var cuerpo = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {cuerpo}");
        return JsonDocument.Parse(cuerpo).RootElement;
    }

    private static string? Texto(JsonElement e, string nombre) =>
        e.TryGetProperty(nombre, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetString() : null;

    [Fact]
    public async Task con_planilla_ver_trae_base_montos_y_total()
    {
        var m = await Preparar("esa-ver");
        await PlusConValor(m, "MontoOPorcentaje", 65m, "Porcentaje");
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-ver.test"), m.Inst, Escala(m.Cat, 1_250_000m));

        var clase = await Json(await c.GetAsync(UrlClase(m)));
        Assert.True(clase.GetProperty("veMontos").GetBoolean());
        var p = clase.GetProperty("puestos")[0];
        Assert.Equal(m.Plaza, p.GetProperty("plazaId").GetInt64());
        Assert.Equal("1250000.00", Texto(p, "base"));
        Assert.Equal("Compuesto", Texto(p, "esquema"));
        Assert.Equal("Disponible", Texto(p, "estadoBase"));
        Assert.Equal("2062500.00", Texto(p, "totalFijo"));
        var plus = p.GetProperty("pluses")[0];
        Assert.Equal("Calculado", Texto(plus, "estado"));
        Assert.Equal("812500.00", Texto(plus, "montoFijo"));

        var det = await Json(await c.GetAsync(UrlPuesto(m.Plaza)));
        Assert.True(det.GetProperty("veMontos").GetBoolean());
        Assert.Equal("2062500.00", Texto(det.GetProperty("puesto"), "totalFijo"));
        Assert.Equal("812500.00", Texto(det.GetProperty("pluses")[0], "montoFijo"));
    }

    [Fact]
    public async Task con_solo_manual_puestos_ver_no_viaja_ningun_monto()
    {
        var m = await Preparar("esa-solo");
        await PlusConValor(m, "Monetario", 77123.45m);
        var u = await _d.Usuario(m.Inst, "u@esa-solo.test", false, ("manual-puestos", "ver"));
        var c = Cliente(u, m.Inst, Escala(m.Cat, 1_250_000m));

        foreach (var url in new[] { UrlClase(m), UrlPuesto(m.Plaza) })
        {
            var r = await c.GetAsync(url);
            var cuerpo = await r.Content.ReadAsStringAsync();
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {cuerpo}");
            Assert.DoesNotContain("77123", cuerpo);
            Assert.DoesNotContain("1250000", cuerpo);
            var j = JsonDocument.Parse(cuerpo).RootElement;
            Assert.False(j.GetProperty("veMontos").GetBoolean());
            var puesto = url == UrlClase(m) ? j.GetProperty("puestos")[0] : j.GetProperty("puesto");
            foreach (var campo in new[] { "estadoBase", "esquema", "base", "totalFijo" }) Assert.Null(Texto(puesto, campo));
            var plus = (url == UrlClase(m) ? puesto : j).GetProperty("pluses")[0];
            Assert.False(string.IsNullOrEmpty(Texto(plus, "codigo")));
            Assert.False(string.IsNullOrEmpty(Texto(plus, "nombre")));
            foreach (var campo in new[] { "tipo", "estado", "montoFijo", "montoPorUnidad" }) Assert.Null(Texto(plus, campo));
            if (url != UrlClase(m))
                foreach (var campo in new[] { "asignadoDesde", "columnas", "historial" })
                    Assert.Equal(JsonValueKind.Null, plus.GetProperty(campo).ValueKind);
        }
    }

    [Fact]
    public async Task administrador_sin_planilla_ver_no_ve_montos()
    {
        var m = await Preparar("esa-admin");
        await PlusConValor(m, "Monetario", 40_000m);
        var u = await _d.Usuario(m.Inst, "admin@esa-admin.test", true);
        var c = Cliente(u, m.Inst, Escala(m.Cat, 1_250_000m));
        Assert.False((await Json(await c.GetAsync(UrlClase(m)))).GetProperty("veMontos").GetBoolean());
        Assert.False((await Json(await c.GetAsync(UrlPuesto(m.Plaza)))).GetProperty("veMontos").GetBoolean());
    }

    [Fact]
    public async Task con_el_modulo_inactivo_la_pestana_responde_y_no_muestra_montos()
    {
        var m = await Preparar("esa-inactivo", modulo: false);
        await PlusConValor(m, "Monetario", 40_000m);
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-inactivo.test"), m.Inst, Escala(m.Cat, 1_250_000m));
        var r = await c.GetAsync(UrlClase(m));
        var cuerpo = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {cuerpo}");
        Assert.False(JsonDocument.Parse(cuerpo).RootElement.GetProperty("veMontos").GetBoolean());
        Assert.DoesNotContain("40000", cuerpo);
    }

    [Fact]
    public async Task sin_escala_muestra_la_etiqueta_de_la_categoria_y_no_hay_total()
    {
        var m = await Preparar("esa-sinescala");
        await PlusConValor(m, "MontoOPorcentaje", 65m, "Porcentaje");
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-sinescala.test"), m.Inst); // escala real, sin escala aprobada: null
        var p = (await Json(await c.GetAsync(UrlClase(m)))).GetProperty("puestos")[0];
        Assert.Equal("SinEscala", Texto(p, "estadoBase"));
        Assert.Null(Texto(p, "base"));
        Assert.Equal("Compuesto", Texto(p, "esquema"));
        Assert.Null(Texto(p, "totalFijo"));
        var plus = p.GetProperty("pluses")[0];
        Assert.Equal("SinEscala", Texto(plus, "estado"));
        Assert.Null(Texto(plus, "montoFijo"));
        Assert.Null(Texto(plus, "montoPorUnidad"));
    }

    /// <summary>
    /// Escala real (sin reemplazar IEscalaSalarial), por los mismos pasos que EscalaPuntaAPuntaTests: crear con fecha de aplicacion
    /// hoy, fijar el monto de la linea de la categoria, enviar y aprobar otra persona con step-up.
    /// </summary>
    private async Task AprobarEscalaReal(Mundo m, string codigo, object montosLinea)
    {
        var arma = _d.Cliente(await _d.UsuarioPlanilla(m.Inst, $"arma@{codigo}.test", "ver", "configurar"), m.Inst);
        var revisa = _d.Cliente(await _d.UsuarioPlanilla(m.Inst, $"revisa@{codigo}.test", "ver", "revisar"), m.Inst);
        var creada = await arma.PostAsJsonAsync("/planillas/escalas", new
        {
            fechaAplicacion = Hoy.ToString("yyyy-MM-dd"), aplicaSalarioGlobal = false, tipoProfesional = (string?)null, valorProfesional = (decimal?)null,
            tipoNoProfesional = (string?)null, valorNoProfesional = (decimal?)null, resolucion = (string?)null, observacion = (string?)null,
        });
        Assert.True(creada.StatusCode == HttpStatusCode.Created, await creada.Content.ReadAsStringAsync());
        var id = JsonDocument.Parse(await creada.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt64();
        var detalle = JsonDocument.Parse(await arma.GetStringAsync($"/planillas/escalas/{id}")).RootElement;
        var linea = detalle.GetProperty("lineas").EnumerateArray()
            .Single(l => l.GetProperty("categoriaSalarialId").GetInt64() == m.Cat).GetProperty("id").GetInt64();
        var ajuste = await arma.PutAsJsonAsync($"/planillas/escalas/{id}/lineas/{linea}", montosLinea);
        Assert.True(ajuste.StatusCode == HttpStatusCode.OK, await ajuste.Content.ReadAsStringAsync());
        var enviada = await arma.PostAsync($"/planillas/escalas/{id}/enviar", null);
        Assert.True(enviada.StatusCode == HttpStatusCode.OK, await enviada.Content.ReadAsStringAsync());
        var ok = await revisa.PostAprobarAsync($"/planillas/escalas/{id}/aprobar");
        Assert.True(ok.StatusCode == HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task con_escala_aprobada_real_trae_base_y_calcula_el_porcentaje()
    {
        var m = await Preparar("esa-real");
        await PlusConValor(m, "MontoOPorcentaje", 10m, "Porcentaje");
        await AprobarEscalaReal(m, "esa-real", new { montoBase = 500000m });
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-real.test"), m.Inst); // sin reemplazar IEscalaSalarial

        var p = (await Json(await c.GetAsync(UrlClase(m)))).GetProperty("puestos")[0];
        Assert.Equal("Disponible", Texto(p, "estadoBase"));
        Assert.Equal("Compuesto", Texto(p, "esquema"));
        Assert.Equal("500000.00", Texto(p, "base"));
        var plus = p.GetProperty("pluses")[0];
        Assert.Equal("Calculado", Texto(plus, "estado"));
        Assert.Equal("50000.00", Texto(plus, "montoFijo"));
        Assert.Equal("550000.00", Texto(p, "totalFijo"));
    }

    [Fact]
    public async Task con_escala_real_global_el_total_es_el_monto_global()
    {
        var m = await Preparar("esa-realg", tipo: TipoCategoriaSalarial.Global);
        await AprobarEscalaReal(m, "esa-realg", new { montoBase = 300000m, montoGlobal = 900000m });
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-realg.test"), m.Inst); // sin reemplazar IEscalaSalarial

        var p = (await Json(await c.GetAsync(UrlClase(m)))).GetProperty("puestos")[0];
        Assert.Equal("Disponible", Texto(p, "estadoBase"));
        Assert.Equal("Global", Texto(p, "esquema"));
        Assert.Equal("900000.00", Texto(p, "totalFijo"));
    }

    [Fact]
    public async Task plus_de_puntos_se_lee_SegunCarrera()
    {
        var m = await Preparar("esa-puntos");
        await PlusConValor(m, "Numerico", 3m, null, "Puntos");
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-puntos.test"), m.Inst, Escala(m.Cat, 1_000_000m));
        var plus = (await Json(await c.GetAsync(UrlClase(m)))).GetProperty("puestos")[0].GetProperty("pluses")[0];
        Assert.Equal("SegunCarrera", Texto(plus, "estado"));
        Assert.Equal("Puntos", Texto(plus, "tipo"));
        Assert.Null(Texto(plus, "montoFijo"));
    }

    [Fact]
    public async Task detalle_trae_columnas_valor_vigente_e_historial()
    {
        var m = await Preparar("esa-detalle");
        var plus = await Plus(m.Inst);
        var a = await Columna(m.Inst, plus, "Monetario", 1);
        var b = await Columna(m.Inst, plus, "Monetario", 2);
        var asig = await Asignar(m.Inst, m.Plaza, plus);
        await Valor(m.Inst, asig, a, Hoy.AddDays(-20), Hoy.AddDays(-10), 30_000m);
        var vigenteA = await Valor(m.Inst, asig, a, Hoy.AddDays(-10), null, 40_000m);
        await Valor(m.Inst, asig, b, Hoy.AddDays(-15), null, 5_000m);
        await RetirarColumna(m.Inst, b);
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-detalle.test"), m.Inst, Escala(m.Cat, 1_000_000m));

        var d = (await Json(await c.GetAsync(UrlPuesto(m.Plaza)))).GetProperty("pluses")[0];
        var columnas = d.GetProperty("columnas");
        Assert.Equal(1, columnas.GetArrayLength());
        Assert.Equal(a, columnas[0].GetProperty("columnaId").GetInt64());
        Assert.Equal(vigenteA, columnas[0].GetProperty("vigente").GetProperty("id").GetInt64());
        var historial = d.GetProperty("historial");
        Assert.Equal(3, historial.GetArrayLength());
        var desdes = historial.EnumerateArray().Select(h => DateOnly.Parse(h.GetProperty("vigenteDesde").GetString()!)).ToList();
        Assert.Equal(desdes.OrderByDescending(x => x), desdes);
        Assert.Equal(1, historial.EnumerateArray().Count(h => h.GetProperty("columnaRetirada").GetBoolean()));
    }

    [Fact]
    public async Task plus_sin_columnas_y_clase_sin_plazas()
    {
        var m = await Preparar("esa-vacio");
        var plus = await Plus(m.Inst);
        await Asignar(m.Inst, m.Plaza, plus);
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-vacio.test"), m.Inst, Escala(m.Cat, 1_000_000m));
        var d = (await Json(await c.GetAsync(UrlPuesto(m.Plaza)))).GetProperty("pluses")[0];
        Assert.Equal("SinValores", Texto(d, "estado"));
        Assert.Equal(0, d.GetProperty("columnas").GetArrayLength());

        await using var db = _d.Admin();
        var vacia = new ClasePuesto { InstitucionId = m.Inst, Codigo = "CV" + Guid.NewGuid().ToString("N")[..8], Nombre = "Vacia", Estrato = "Profesional" };
        db.ClasesPuesto.Add(vacia);
        await db.SaveChangesAsync();
        var j = await Json(await c.GetAsync($"/manual-puestos/clases/{vacia.Id}/estructura-salarial"));
        Assert.True(j.GetProperty("veMontos").GetBoolean());
        Assert.Equal(0, j.GetProperty("puestos").GetArrayLength());
    }

    [Fact]
    public async Task plazas_eliminadas_no_aparecen()
    {
        var m = await Preparar("esa-elim");
        var eliminada = await Plaza(m.Inst, m.Clase, EstadoPlaza.Eliminada);
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-elim.test"), m.Inst, Escala(m.Cat, 1_000_000m));
        var puestos = (await Json(await c.GetAsync(UrlClase(m)))).GetProperty("puestos");
        Assert.DoesNotContain(puestos.EnumerateArray(), p => p.GetProperty("plazaId").GetInt64() == eliminada);
        Assert.Equal(1, puestos.GetArrayLength());
    }

    [Fact]
    public async Task clase_inexistente_404()
    {
        var m = await Preparar("esa-404c");
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-404c.test"), m.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/manual-puestos/clases/999999999/estructura-salarial")).StatusCode);
    }

    [Fact]
    public async Task plaza_inexistente_o_eliminada_404()
    {
        var m = await Preparar("esa-404p");
        var eliminada = await Plaza(m.Inst, m.Clase, EstadoPlaza.Eliminada);
        var c = Cliente(await UsuarioMixto(m.Inst, "u@esa-404p.test"), m.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(UrlPuesto(999999999))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(UrlPuesto(eliminada))).StatusCode);
    }

    [Fact]
    public async Task otra_institucion_404()
    {
        var a = await Preparar("esa-otra-a");
        var b = await Preparar("esa-otra-b");
        var c = Cliente(await UsuarioMixto(b.Inst, "u@esa-otra-b.test"), b.Inst);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(UrlClase(a))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(UrlPuesto(a.Plaza))).StatusCode);
    }

    [Fact]
    public async Task sin_manual_puestos_ver_403()
    {
        var m = await Preparar("esa-403");
        var u = await _d.Usuario(m.Inst, "u@esa-403.test", false, ("personas", "ver"));
        var c = Cliente(u, m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(UrlClase(m))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(UrlPuesto(m.Plaza))).StatusCode);
    }
}
