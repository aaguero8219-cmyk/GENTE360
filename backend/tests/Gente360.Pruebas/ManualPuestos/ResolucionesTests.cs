using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.ManualPuestos;

/// <summary>
/// Inc 30 §6.5: resolucion legal (pluses por puesto) con observaciones obligatorias, historial derivado de las filas,
/// atomicidad del guardado y RLS de planilla.plus_puesto. HTTP real contra Postgres con el rol de la app.
/// </summary>
public class ResolucionesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Mundo(DatosTenant D, long Inst, long Clase, long Plaza, HttpClient Gestor, HttpClient Lector, long GestorId);

    private async Task<NpgsqlConnection> ConexionApp(long institucion)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", institucion.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    private async Task<long> InsertarPlus(long inst, string codigo, bool activo = true)
    {
        await using var cn = await ConexionApp(inst);
        await using var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, creado_por, creado_en)
              VALUES (@i, @c, 'Plus ' || @c, 'Anios', @a, 1, now()) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("c", codigo);
        cmd.Parameters.AddWithValue("a", activo);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static string Cod(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private static async Task<long> NuevaPlaza(DatosTenant d, long inst, string numero, long? clase)
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = "C", Jornada = "TC", Condicion = Condicion.Propiedad,
            ClaseDePuestoId = clase, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<Mundo> Preparar(string codigo)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long clase;
        await using (var db = d.Admin())
        {
            var x = new ClasePuesto { InstitucionId = inst, Codigo = "CL-" + codigo, Nombre = "Profesional " + codigo };
            db.ClasesPuesto.Add(x);
            await db.SaveChangesAsync();
            clase = x.Id;
        }
        var plaza = await NuevaPlaza(d, inst, "P-" + codigo, clase);
        var g = await d.Usuario(inst, $"g@{codigo}.test", false, ("manual-puestos", "ver"), ("manual-puestos", "gestionar"));
        var l = await d.Usuario(inst, $"l@{codigo}.test", false, ("manual-puestos", "ver"));
        return new Mundo(d, inst, clase, plaza, d.Cliente(g, inst), d.Cliente(l, inst), g);
    }

    private static string Url(long plaza) => $"/manual-puestos/puestos/{plaza}/resoluciones";

    private static Task<HttpResponseMessage> Put(HttpClient c, long plaza, object[]? asignar = null, object[]? quitar = null) =>
        c.PutAsJsonAsync(Url(plaza), new { asignar = asignar ?? [], quitar = quitar ?? [] });

    private static object A(long plus, string? obs = "Resolucion RH 001-2026") => new { plusId = plus, observacion = obs };

    private static async Task<JsonElement> Leer(HttpClient c, long plaza)
    {
        var r = await c.GetAsync(Url(plaza));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static int Cuenta(JsonElement e, string prop) => e.GetProperty(prop).GetArrayLength();

    [Fact]
    public async Task asignar_exige_observacion()
    {
        var m = await Preparar("res-obs");
        var plus = await InsertarPlus(m.Inst, Cod("OBS"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [A(plus, null)])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [A(plus, "   ")])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [A(plus, new string('x', 1001))])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza)).StatusCode); // ambas vacias
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [A(plus), A(plus)])).StatusCode); // repetido
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(m.Gestor, m.Plaza, [A(plus)], [A(plus)])).StatusCode); // en ambas listas
        Assert.Equal(0, Cuenta(await Leer(m.Gestor, m.Plaza), "vigentes"));
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [A(plus, new string('x', 1000))])).StatusCode);
    }

    [Fact]
    public async Task asignar_plus_inactivo_409()
    {
        var m = await Preparar("res-inac");
        var inactivo = await InsertarPlus(m.Inst, Cod("INA"), activo: false);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(m.Gestor, m.Plaza, [A(inactivo)])).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(m.Gestor, m.Plaza, [A(long.MaxValue - 5)])).StatusCode); // inexistente
        Assert.Equal(0, Cuenta(await Leer(m.Gestor, m.Plaza), "vigentes"));
    }

    [Fact]
    public async Task asignar_dos_veces_409()
    {
        var m = await Preparar("res-dos");
        var plus = await InsertarPlus(m.Inst, Cod("DOS"));
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [A(plus)])).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(m.Gestor, m.Plaza, [A(plus)])).StatusCode);
        // Quitar uno que no esta vigente tambien es 409.
        var otro = await InsertarPlus(m.Inst, Cod("OTR"));
        Assert.Equal(HttpStatusCode.Conflict, (await Put(m.Gestor, m.Plaza, quitar: [A(otro)])).StatusCode);
    }

    [Fact]
    public async Task quitar_deja_historial_y_permite_reasignar()
    {
        var m = await Preparar("res-hist");
        var plus = await InsertarPlus(m.Inst, Cod("HIS"));
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [A(plus, "alta uno")])).StatusCode);
        var g1 = await Leer(m.Gestor, m.Plaza);
        Assert.Equal(1, Cuenta(g1, "vigentes"));
        Assert.Equal("alta uno", g1.GetProperty("vigentes")[0].GetProperty("observacion").GetString());
        Assert.Equal(0, Cuenta(g1, "disponibles"));

        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, quitar: [A(plus, "baja uno")])).StatusCode);
        var g2 = await Leer(m.Gestor, m.Plaza);
        Assert.Equal(0, Cuenta(g2, "vigentes"));
        Assert.Equal(1, Cuenta(g2, "disponibles"));
        Assert.Equal(2, Cuenta(g2, "historial"));
        Assert.Equal("retirado", g2.GetProperty("historial")[0].GetProperty("accion").GetString());
        Assert.Equal("baja uno", g2.GetProperty("historial")[0].GetProperty("observacion").GetString());
        Assert.Equal("asignado", g2.GetProperty("historial")[1].GetProperty("accion").GetString());
        Assert.Equal(m.GestorId, g2.GetProperty("historial")[0].GetProperty("usuarioId").GetInt64());

        // Reasignar crea una fila nueva; el historial acumula 3 eventos.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [A(plus, "alta dos")])).StatusCode);
        var g3 = await Leer(m.Gestor, m.Plaza);
        Assert.Equal(1, Cuenta(g3, "vigentes"));
        Assert.Equal(3, Cuenta(g3, "historial"));

        await using var db = m.D.Admin();
        Assert.Equal(2, await db.Bitacora.CountAsync(b => b.InstitucionId == m.Inst && b.Accion == "puesto_plus_asignado"));
        var ret = await db.Bitacora.SingleAsync(b => b.InstitucionId == m.Inst && b.Accion == "puesto_plus_retirado");
        Assert.Contains(plus.ToString(), ret.ValorAnterior);
        Assert.Contains(m.Plaza.ToString(), ret.ValorAnterior);
        Assert.DoesNotContain("baja uno", ret.ValorAnterior);
    }

    [Fact]
    public async Task varios_cambios_son_atomicos()
    {
        var m = await Preparar("res-atom");
        var a = await InsertarPlus(m.Inst, Cod("AT1"));
        var b = await InsertarPlus(m.Inst, Cod("AT2"));
        var inactivo = await InsertarPlus(m.Inst, Cod("AT3"), activo: false);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [A(a)])).StatusCode);

        // Asigna b (valido), quita a (valido) y asigna un inactivo (invalido): nada cambia.
        var r = await Put(m.Gestor, m.Plaza, [A(b), A(inactivo)], [A(a)]);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var g = await Leer(m.Gestor, m.Plaza);
        Assert.Equal(1, Cuenta(g, "vigentes"));
        Assert.Equal(a, g.GetProperty("vigentes")[0].GetProperty("plusId").GetInt64());
        Assert.Equal(1, Cuenta(g, "historial"));
        await using var db = m.D.Admin();
        Assert.Equal(1, await db.Bitacora.CountAsync(x => x.InstitucionId == m.Inst && x.Accion.StartsWith("puesto_plus_")));

        // Y el mismo cambio sin el invalido se aplica completo.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [A(b)], [A(a)])).StatusCode);
        var g2 = await Leer(m.Gestor, m.Plaza);
        Assert.Equal(b, g2.GetProperty("vigentes").EnumerateArray().Single().GetProperty("plusId").GetInt64());
    }

    [Fact]
    public async Task estructura_incluye_pluses_vigentes()
    {
        var m = await Preparar("res-est");
        var plus = await InsertarPlus(m.Inst, Cod("EST"));
        var otra = await NuevaPlaza(m.D, m.Inst, "P2-res-est", m.Clase);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [A(plus)])).StatusCode);

        var r = await m.Gestor.GetAsync($"/manual-puestos/clases/{m.Clase}/estructura");
        var e = await r.Content.ReadFromJsonAsync<JsonElement>();
        var filas = e.GetProperty("puestos").EnumerateArray().ToList();
        var con = filas.Single(f => f.GetProperty("plazaId").GetInt64() == m.Plaza).GetProperty("pluses");
        Assert.Equal(1, con.GetArrayLength());
        Assert.Equal(plus, con[0].GetProperty("plusId").GetInt64());
        Assert.StartsWith("EST_", con[0].GetProperty("codigo").GetString());
        Assert.False(string.IsNullOrEmpty(con[0].GetProperty("nombre").GetString()));
        Assert.Equal(0, filas.Single(f => f.GetProperty("plazaId").GetInt64() == otra).GetProperty("pluses").GetArrayLength());

        // Retirado deja de aparecer.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, quitar: [A(plus)])).StatusCode);
        var e2 = await (await m.Gestor.GetAsync($"/manual-puestos/clases/{m.Clase}/estructura")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, e2.GetProperty("puestos").EnumerateArray().Single(f => f.GetProperty("plazaId").GetInt64() == m.Plaza)
            .GetProperty("pluses").GetArrayLength());
    }

    [Fact]
    public async Task respuesta_no_trae_montos_ni_estructura()
    {
        var m = await Preparar("res-mont");
        var plus = await InsertarPlus(m.Inst, Cod("MON"));
        await using (var cn = await ConexionApp(m.Inst))
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden) VALUES (@i, @p, 'ColumnaSecreta', 'Monetario', 0)", cn))
        {
            cmd.Parameters.AddWithValue("i", m.Inst);
            cmd.Parameters.AddWithValue("p", plus);
            await cmd.ExecuteNonQueryAsync();
        }
        Assert.Equal(HttpStatusCode.NoContent, (await Put(m.Gestor, m.Plaza, [A(plus)])).StatusCode);
        var texto = await (await m.Gestor.GetAsync(Url(m.Plaza))).Content.ReadAsStringAsync();
        var estructura = await (await m.Gestor.GetAsync($"/manual-puestos/clases/{m.Clase}/estructura")).Content.ReadAsStringAsync();
        foreach (var t in new[] { texto, estructura })
        {
            Assert.DoesNotContain("ColumnaSecreta", t);
            Assert.DoesNotContain("columnas", t, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("monto", t, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tipoDato", t, StringComparison.OrdinalIgnoreCase);
        }
        var g = JsonSerializer.Deserialize<JsonElement>(texto);
        Assert.Equal(["asignadoEn", "codigo", "nombre", "observacion", "plusId"],
            g.GetProperty("vigentes")[0].EnumerateObject().Select(p => p.Name).Order().ToArray());
    }

    [Fact]
    public async Task rls_lectura_y_escritura_cruzada_en_plus_puesto()
    {
        var a = await Preparar("res-rls-a");
        var b = await Preparar("res-rls-b");
        var plusA = await InsertarPlus(a.Inst, Cod("RLA"));
        var plusB = await InsertarPlus(b.Inst, Cod("RLB"));
        Assert.Equal(HttpStatusCode.NoContent, (await Put(a.Gestor, a.Plaza, [A(plusA)])).StatusCode);

        // Lectura: B no ve las filas de A.
        await using (var cn = await ConexionApp(b.Inst))
        await using (var cmd = new NpgsqlCommand("SELECT count(*) FROM planilla.plus_puesto WHERE institucion_id = @i", cn))
        {
            cmd.Parameters.AddWithValue("i", a.Inst);
            Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
        }
        // Escritura cruzada: bajo la sesion de B no se inserta una fila de A (politica RLS).
        await using (var cn = await ConexionApp(b.Inst))
        await using (var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_puesto (institucion_id, plaza_id, plus_id, asignado_en, observacion_asignacion)
              VALUES (@i, @pl, @pu, now(), 'x')", cn))
        {
            cmd.Parameters.AddWithValue("i", a.Inst);
            cmd.Parameters.AddWithValue("pl", a.Plaza);
            cmd.Parameters.AddWithValue("pu", plusA);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        // FK compuesta: una fila de B no puede apuntar a una plaza ni a un plus de A.
        await using (var cn = await ConexionApp(b.Inst))
        await using (var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_puesto (institucion_id, plaza_id, plus_id, asignado_en, observacion_asignacion)
              VALUES (@i, @pl, @pu, now(), 'x')", cn))
        {
            cmd.Parameters.AddWithValue("i", b.Inst);
            cmd.Parameters.AddWithValue("pl", a.Plaza);
            cmd.Parameters.AddWithValue("pu", plusB);
            Assert.Equal("23503", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        await using (var cn = await ConexionApp(b.Inst))
        await using (var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_puesto (institucion_id, plaza_id, plus_id, asignado_en, observacion_asignacion)
              VALUES (@i, @pl, @pu, now(), 'x')", cn))
        {
            cmd.Parameters.AddWithValue("i", b.Inst);
            cmd.Parameters.AddWithValue("pl", b.Plaza);
            cmd.Parameters.AddWithValue("pu", plusA);
            Assert.Equal("23503", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        // Observacion vacia la rechaza la BD.
        await using (var cn = await ConexionApp(b.Inst))
        await using (var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_puesto (institucion_id, plaza_id, plus_id, asignado_en, observacion_asignacion)
              VALUES (@i, @pl, @pu, now(), '  ')", cn))
        {
            cmd.Parameters.AddWithValue("i", b.Inst);
            cmd.Parameters.AddWithValue("pl", b.Plaza);
            cmd.Parameters.AddWithValue("pu", plusB);
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
    }

    [Fact]
    public async Task otra_institucion_404()
    {
        var a = await Preparar("res-404-a");
        var b = await Preparar("res-404-b");
        var plusB = await InsertarPlus(b.Inst, Cod("N4B"));
        Assert.Equal(HttpStatusCode.NotFound, (await b.Gestor.GetAsync(Url(a.Plaza))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(b.Gestor, a.Plaza, [A(plusB)])).StatusCode);
        // Plaza sin clase y plaza inexistente.
        var sinClase = await NuevaPlaza(b.D, b.Inst, "SC-res-404", null);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Gestor.GetAsync(Url(sinClase))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(b.Gestor, sinClase, [A(plusB)])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Gestor.GetAsync(Url(long.MaxValue - 3))).StatusCode);
    }

    [Fact]
    public async Task solo_ver_403_en_put()
    {
        var m = await Preparar("res-403");
        var plus = await InsertarPlus(m.Inst, Cod("P43"));
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(m.Lector, m.Plaza, [A(plus)])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Lector.GetAsync(Url(m.Plaza))).StatusCode);
    }

    [Fact]
    public async Task asignaciones_concurrentes_del_mismo_plus_dejan_una_sola_vigente()
    {
        var m = await Preparar("res-conc");
        var plus = await InsertarPlus(m.Inst, Cod("CON"));
        var respuestas = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Put(m.Gestor, m.Plaza, [A(plus)])));
        Assert.Equal(1, respuestas.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(5, respuestas.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(1, Cuenta(await Leer(m.Gestor, m.Plaza), "vigentes"));
        await using var cn = await ConexionApp(m.Inst);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM planilla.plus_puesto WHERE plaza_id = @p AND retirado_en IS NULL", cn);
        cmd.Parameters.AddWithValue("p", m.Plaza);
        Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync())!);
    }
}
