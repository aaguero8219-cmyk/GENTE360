using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 34 T5: captura y cierre de valores de plus por puesto (PUT/POST bajo /planillas, planilla.configurar) y los cierres
/// automaticos al quitar el plus del puesto y al retirar columnas de la estructura. HTTP real con el rol de la app; las filas se
/// leen por SQL con la cadena de administracion (otro pool) y lo que cuenta en una fecha con IEstructuraSalarial.
/// Las pruebas de concurrencia usan clientes con una cadena de app de pool amplio: con la del fixture (MaxPoolSize=1) las
/// peticiones se serializarian en el pool y los bloqueos nunca competirian.
/// </summary>
public class ValoresPuestoTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

    private sealed record Mundo(DatosTenant D, long Inst, long Plaza, HttpClient Cfg, long CfgId, HttpClient Gestor, long GestorId);

    private sealed record Columna(long Id, string Nombre, string TipoDato, int Orden);
    private sealed record Plus(long Id, string Codigo, List<Columna> Columnas);
    private sealed record Fila(long Id, long ColumnaId, DateOnly Desde, DateOnly? Hasta, long? CerradoPor);

    private static string Cod(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private HttpClient ClienteConcurrente(long usuario, long inst)
    {
        var cadena = new NpgsqlConnectionStringBuilder(pg.CadenaApp) { MaxPoolSize = 30 }.ConnectionString;
        var c = new FabricaApi(cadena).CreateClient();
        c.DefaultRequestHeaders.Add("X-Usuario", usuario.ToString());
        c.DefaultRequestHeaders.Add("X-Institucion", inst.ToString());
        return c;
    }

    private async Task<Mundo> Preparar(string codigo, bool concurrente = false)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        long clase, plaza;
        await using (var db = d.Admin())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = {0}", inst);
            var c = new ClasePuesto { InstitucionId = inst, Codigo = "CL-" + codigo, Nombre = "Clase " + codigo };
            db.ClasesPuesto.Add(c);
            await db.SaveChangesAsync();
            clase = c.Id;
            var p = new Plaza
            {
                InstitucionId = inst, Numero = "P-" + codigo, Clase = "C", Jornada = "TC", Condicion = Condicion.Propiedad,
                ClaseDePuestoId = clase, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Plazas.Add(p);
            await db.SaveChangesAsync();
            plaza = p.Id;
        }
        var cfg = await d.UsuarioPlanilla(inst, $"cfg@{codigo}.test", "ver", "configurar");
        var gestor = await d.Usuario(inst, $"g@{codigo}.test", false, ("manual-puestos", "ver"), ("manual-puestos", "gestionar"));
        return concurrente
            ? new Mundo(d, inst, plaza, ClienteConcurrente(cfg, inst), cfg, ClienteConcurrente(gestor, inst), gestor)
            : new Mundo(d, inst, plaza, d.Cliente(cfg, inst), cfg, d.Cliente(gestor, inst), gestor);
    }

    private static async Task<Plus> CrearPlus(HttpClient cfg, string tipo = "Cantidad")
    {
        var r = await cfg.PostAsJsonAsync("/planillas/pluses", new { codigo = Cod("VP"), descripcion = "Plus de prueba", tipo });
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<Plus>())!;
    }

    private static Task<HttpResponseMessage> PutEstructura(HttpClient cfg, long plus, params object[] columnas) =>
        cfg.PutAsJsonAsync($"/planillas/pluses/{plus}/estructura", new { columnas });

    private static async Task<List<Columna>> Estructura(HttpClient cfg, long plus, params object[] columnas)
    {
        var r = await PutEstructura(cfg, plus, columnas);
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<Plus>())!.Columnas.OrderBy(c => c.Orden).ToList();
    }

    private static object Col(string nombre, string tipoDato, long? id = null) => new { id, nombre, tipoDato };

    private static Task<HttpResponseMessage> PutResoluciones(HttpClient gestor, long plaza, long plus, bool quitar) =>
        gestor.PutAsJsonAsync($"/manual-puestos/puestos/{plaza}/resoluciones", quitar
            ? new { asignar = Array.Empty<object>(), quitar = new object[] { new { plusId = plus, observacion = "Retiro RH" } } }
            : new { asignar = new object[] { new { plusId = plus, observacion = "Resolucion RH" } }, quitar = Array.Empty<object>() });

    private static async Task Asignar(HttpClient gestor, long plaza, long plus)
    {
        var r = await PutResoluciones(gestor, plaza, plus, false);
        Assert.True(r.StatusCode == HttpStatusCode.NoContent, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    private static async Task Quitar(HttpClient gestor, long plaza, long plus)
    {
        var r = await PutResoluciones(gestor, plaza, plus, true);
        Assert.True(r.StatusCode == HttpStatusCode.NoContent, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    private static string UrlValores(long plaza, long plus) => $"/planillas/puestos/{plaza}/pluses/{plus}/valores";

    private static Task<HttpResponseMessage> Capturar(HttpClient c, long plaza, long plus, DateOnly? desde, params object[] valores) =>
        c.PutAsJsonAsync(UrlValores(plaza, plus), new { vigenteDesde = desde?.ToString("yyyy-MM-dd"), valores });

    private static async Task CapturarOk(HttpClient c, long plaza, long plus, DateOnly desde, params object[] valores)
    {
        var r = await Capturar(c, plaza, plus, desde, valores);
        Assert.True(r.StatusCode == HttpStatusCode.NoContent, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    private static Task<HttpResponseMessage> Cerrar(HttpClient c, long plaza, long plus, long valor, DateOnly? hasta) =>
        c.PostAsJsonAsync($"{UrlValores(plaza, plus)}/{valor}/cerrar", new { hasta = hasta?.ToString("yyyy-MM-dd") });

    private static object V(long columnaId, string? numero = null, string? modo = null, string? texto = null) =>
        new { columnaId, modo, numero, texto };

    private static async Task<JsonElement> Error(HttpResponseMessage r, HttpStatusCode esperado, string codigo)
    {
        var cuerpo = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode} {cuerpo}");
        var json = JsonDocument.Parse(cuerpo).RootElement;
        Assert.Equal(codigo, json.GetProperty("codigo").GetString());
        return json;
    }

    private async Task<List<Fila>> Filas(long plaza, long? plus = null)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            @"SELECT v.id, v.columna_id, v.vigente_desde, v.vigente_hasta, v.cerrado_por
              FROM planilla.valor_plus_puesto v JOIN planilla.plus_puesto pp ON pp.id = v.plus_puesto_id
              WHERE pp.plaza_id = @z AND (@p::bigint IS NULL OR pp.plus_id = @p) ORDER BY v.id", cn);
        cmd.Parameters.AddWithValue("z", plaza);
        cmd.Parameters.Add(new NpgsqlParameter("p", NpgsqlTypes.NpgsqlDbType.Bigint) { Value = (object?)plus ?? DBNull.Value });
        await using var rd = await cmd.ExecuteReaderAsync();
        var lista = new List<Fila>();
        while (await rd.ReadAsync())
            lista.Add(new Fila(rd.GetInt64(0), rd.GetInt64(1), rd.GetFieldValue<DateOnly>(2),
                rd.IsDBNull(3) ? null : rd.GetFieldValue<DateOnly>(3), rd.IsDBNull(4) ? null : rd.GetInt64(4)));
        return lista;
    }

    private async Task<ResultadoPlusPuesto?> Servicio(long inst, long plaza, long plus, DateOnly fecha)
    {
        await using var fabrica = new FabricaApi(pg.CadenaApp);
        using var scope = fabrica.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
        return await scope.ServiceProvider.GetRequiredService<IEstructuraSalarial>().PlusDelPuestoAsync(inst, plaza, plus, fecha, CancellationToken.None);
    }

    /// <summary>Plus Cantidad con una columna Monetario, asignado a la plaza del mundo.</summary>
    private async Task<(Plus Plus, long Col)> PlusMonetario(Mundo m)
    {
        var p = await CrearPlus(m.Cfg);
        var cols = await Estructura(m.Cfg, p.Id, Col("Monto", "Monetario"));
        await Asignar(m.Gestor, m.Plaza, p.Id);
        return (p, cols[0].Id);
    }

    [Fact]
    public async Task reemplazar_cierra_el_anterior_en_el_inicio_del_nuevo()
    {
        var m = await Preparar("vp-reemp");
        var (p, col) = await PlusMonetario(m);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1000.00"));
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(10), V(col, "2000"));

        var filas = await Filas(m.Plaza);
        Assert.Equal(2, filas.Count);
        Assert.Equal(Hoy.AddDays(10), filas[0].Hasta);
        Assert.Equal(m.CfgId, filas[0].CerradoPor);
        Assert.Null(filas[1].Hasta);
        Assert.Equal(1000m, (await Servicio(m.Inst, m.Plaza, p.Id, Hoy.AddDays(9)))!.MontoFijo);
        Assert.Equal(2000m, (await Servicio(m.Inst, m.Plaza, p.Id, Hoy.AddDays(10)))!.MontoFijo);
    }

    [Fact]
    public async Task vigente_desde_igual_o_anterior_al_que_reemplaza_da_400()
    {
        var m = await Preparar("vp-ant");
        var (p, col) = await PlusMonetario(m);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1000"));
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(10), V(col, "2000"));

        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(10), V(col, "3000")), HttpStatusCode.BadRequest, "fecha_invalida");
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(3), V(col, "3000")), HttpStatusCode.BadRequest, "fecha_invalida");
        Assert.Equal(2, (await Filas(m.Plaza)).Count);
    }

    [Fact]
    public async Task vigente_desde_anterior_a_la_asignacion_da_400_y_futura_se_acepta()
    {
        var m = await Preparar("vp-asig");
        var (p, col) = await PlusMonetario(m);
        var e = await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(-1), V(col, "1000")), HttpStatusCode.BadRequest, "fecha_invalida");
        Assert.True(e.GetProperty("errores").TryGetProperty("vigenteDesde", out _));
        Assert.Empty(await Filas(m.Plaza));
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(30), V(col, "1000"));
        Assert.Single(await Filas(m.Plaza));
    }

    [Fact]
    public async Task vigente_desde_y_valores_son_obligatorios()
    {
        var m = await Preparar("vp-forma");
        var (p, col) = await PlusMonetario(m);
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, null, V(col, "1000")), HttpStatusCode.BadRequest, "fecha_invalida");
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy), HttpStatusCode.BadRequest, "valor_invalido");
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1"), V(col, "2")), HttpStatusCode.BadRequest, "valor_invalido");
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy, new { numero = "1" }), HttpStatusCode.BadRequest, "valor_invalido");
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy, [.. Enumerable.Range(0, 51).Select(i => V(col, "1"))]),
            HttpStatusCode.BadRequest, "valor_invalido");
        Assert.Empty(await Filas(m.Plaza));
    }

    [Fact]
    public async Task captura_parcial_conserva_lo_omitido_y_lo_identico_no_crea_fila()
    {
        var m = await Preparar("vp-parc");
        var p = await CrearPlus(m.Cfg);
        var cols = await Estructura(m.Cfg, p.Id, Col("A", "Monetario"), Col("B", "Monetario"));
        await Asignar(m.Gestor, m.Plaza, p.Id);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(cols[0].Id, "100"), V(cols[1].Id, "200"));
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(1), V(cols[0].Id, "150"));

        var filas = await Filas(m.Plaza);
        Assert.Equal(3, filas.Count);
        Assert.Null(filas.Single(f => f.ColumnaId == cols[1].Id).Hasta);

        int Registros() { using var db = m.D.Admin(); return db.Bitacora.Count(b => b.InstitucionId == m.Inst && b.Accion == "puesto_plus_valor_registrado"); }
        var antes = Registros();
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(5), V(cols[0].Id, "150.00"));
        Assert.Equal(3, (await Filas(m.Plaza)).Count);
        Assert.Equal(antes, Registros());
    }

    [Fact]
    public async Task validacion_acumula_todos_los_errores()
    {
        var m = await Preparar("vp-acum");
        var p = await CrearPlus(m.Cfg);
        var c = await Estructura(m.Cfg, p.Id, Col("Mon", "Monetario"), Col("MoP", "MontoOPorcentaje"),
            Col("CMoP", "CantidadDeMontoOPorcentaje"), Col("Txt", "Texto"), Col("Num", "Numerico"));
        await Asignar(m.Gestor, m.Plaza, p.Id);

        var e = await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy,
                V(c[0].Id, "0"),
                V(c[1].Id, "5"),
                V(c[2].Id, "100.0001", "Porcentaje"),
                V(c[3].Id, texto: new string('x', 201)),
                V(c[4].Id, "5", texto: "x")),
            HttpStatusCode.BadRequest, "valor_invalido");
        var errores = e.GetProperty("errores");
        for (var i = 0; i < 5; i++) Assert.True(errores.TryGetProperty($"valores[{i}]", out _), $"falta valores[{i}]");
        Assert.Empty(await Filas(m.Plaza));

        // Los mismos tipos con valores correctos entran.
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(c[0].Id, "0.01"), V(c[1].Id, "5", "Monto"), V(c[2].Id, "100.0000", "Porcentaje"),
            V(c[3].Id, texto: " " + new string('x', 200) + " "), V(c[4].Id, "-3.1234"));
        Assert.Equal(5, (await Filas(m.Plaza)).Count);
    }

    [Fact]
    public async Task numero_con_formato_local_se_rechaza()
    {
        var m = await Preparar("vp-loc");
        var (p, col) = await PlusMonetario(m);
        foreach (var n in new[] { "1.250.000,50", "65,5", " ", "1e3", "100000000000000.00" })
            await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy, V(col, n)), HttpStatusCode.BadRequest, "valor_invalido");
        Assert.Empty(await Filas(m.Plaza));
    }

    [Fact]
    public async Task columna_ajena_o_retirada_da_400()
    {
        var m = await Preparar("vp-col");
        var p = await CrearPlus(m.Cfg);
        var cols = await Estructura(m.Cfg, p.Id, Col("A", "Monetario"), Col("B", "Monetario"));
        await Asignar(m.Gestor, m.Plaza, p.Id);
        var otro = await CrearPlus(m.Cfg);
        var ajena = (await Estructura(m.Cfg, otro.Id, Col("X", "Monetario")))[0].Id;

        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy, V(ajena, "1")), HttpStatusCode.BadRequest, "columna_no_vigente");
        await Estructura(m.Cfg, p.Id, Col("A", "Monetario", cols[0].Id));
        // Columna retirada mezclada con un valor invalido y una fecha invalida: manda columna_no_vigente.
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(-1), V(cols[1].Id, "1"), V(cols[0].Id, "0")),
            HttpStatusCode.BadRequest, "columna_no_vigente");
        Assert.Empty(await Filas(m.Plaza));
    }

    [Fact]
    public async Task plus_no_asignado_da_409()
    {
        var m = await Preparar("vp-noasig");
        var p = await CrearPlus(m.Cfg);
        var col = (await Estructura(m.Cfg, p.Id, Col("A", "Monetario")))[0].Id;
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1")), HttpStatusCode.Conflict, "plus_no_asignado");

        await Asignar(m.Gestor, m.Plaza, p.Id);
        await Quitar(m.Gestor, m.Plaza, p.Id);
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1")), HttpStatusCode.Conflict, "plus_no_asignado");

        Assert.Equal(HttpStatusCode.NotFound, (await Capturar(m.Cfg, long.MaxValue - 7, p.Id, Hoy, V(col, "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Capturar(m.Cfg, m.Plaza, long.MaxValue - 7, Hoy, V(col, "1"))).StatusCode);
        Assert.Empty(await Filas(m.Plaza));
    }

    [Fact]
    public async Task plus_de_puntos_da_400()
    {
        var m = await Preparar("vp-pts");
        var p = await CrearPlus(m.Cfg, "Puntos");
        var col = (await Estructura(m.Cfg, p.Id, Col("A", "Numerico")))[0].Id;
        await Asignar(m.Gestor, m.Plaza, p.Id);
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1")), HttpStatusCode.BadRequest, "plus_puntos_desde_carrera");
        Assert.Empty(await Filas(m.Plaza));
    }

    [Fact]
    public async Task capturar_exige_planilla_configurar()
    {
        var m = await Preparar("vp-perm");
        var (p, col) = await PlusMonetario(m);
        var ver = m.D.Cliente(await m.D.UsuarioPlanilla(m.Inst, "ver@vp-perm.test", "ver"), m.Inst);
        var admin = m.D.Cliente(await m.D.Usuario(m.Inst, "admin@vp-perm.test", admin: true), m.Inst);

        Assert.Equal(HttpStatusCode.Forbidden, (await Capturar(m.Gestor, m.Plaza, p.Id, Hoy, V(col, "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Capturar(ver, m.Plaza, p.Id, Hoy, V(col, "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Capturar(admin, m.Plaza, p.Id, Hoy, V(col, "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Cerrar(admin, m.Plaza, p.Id, 1, Hoy)).StatusCode);

        await using (var db = m.D.Admin())
            await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[]'::jsonb WHERE id = {0}", m.Inst);
        Assert.Equal(HttpStatusCode.Forbidden, (await Capturar(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1"))).StatusCode);
        Assert.Empty(await Filas(m.Plaza));
    }

    [Fact]
    public async Task cerrar_un_valor()
    {
        var m = await Preparar("vp-cerrar");
        var (p, col) = await PlusMonetario(m);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1000"));
        var valor = (await Filas(m.Plaza)).Single().Id;

        await Error(await Cerrar(m.Cfg, m.Plaza, p.Id, valor, null), HttpStatusCode.BadRequest, "fecha_invalida");
        await Error(await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(-1)), HttpStatusCode.BadRequest, "fecha_invalida");
        Assert.Equal(HttpStatusCode.NoContent, (await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(5))).StatusCode);
        var f = (await Filas(m.Plaza)).Single();
        Assert.Equal(Hoy.AddDays(5), f.Hasta);
        Assert.Equal(m.CfgId, f.CerradoPor);
        Assert.Equal(1000m, (await Servicio(m.Inst, m.Plaza, p.Id, Hoy.AddDays(4)))!.MontoFijo);
        Assert.Equal(EstadoPlusPuesto.SinValores, (await Servicio(m.Inst, m.Plaza, p.Id, Hoy.AddDays(5)))!.Estado);

        await Error(await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(6)), HttpStatusCode.Conflict, "valor_cerrado");

        // Valor de otro plus de la misma plaza, pedido por la ruta del primero: 404.
        var (otro, colOtro) = await PlusMonetario(m);
        await CapturarOk(m.Cfg, m.Plaza, otro.Id, Hoy, V(colOtro, "5"));
        var ajeno = (await Filas(m.Plaza, otro.Id)).Single().Id;
        Assert.Equal(HttpStatusCode.NotFound, (await Cerrar(m.Cfg, m.Plaza, p.Id, ajeno, Hoy.AddDays(5))).StatusCode);
        Assert.Null((await Filas(m.Plaza, otro.Id)).Single().Hasta);
    }

    [Fact]
    public async Task cerrar_un_valor_futuro_en_su_inicio_lo_anula()
    {
        var m = await Preparar("vp-anula");
        var (p, col) = await PlusMonetario(m);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(30), V(col, "1000"));
        var valor = (await Filas(m.Plaza)).Single().Id;

        Assert.Equal(HttpStatusCode.NoContent, (await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(30))).StatusCode);
        var f = (await Filas(m.Plaza)).Single();
        Assert.Equal(f.Desde, f.Hasta);

        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "800"));
        Assert.Equal(2, (await Filas(m.Plaza)).Count);
    }

    /// <summary>
    /// Hallazgo F1: un «Rige desde» futuro mal digitado cerraba el valor anterior en esa fecha y no habia forma de corregirlo.
    /// Fechas relativas a hoy (el caso de la revision: V1 desde 2027-01-01, error 2028-01-01, correcto 2027-02-01).
    /// </summary>
    [Fact]
    public async Task corregir_un_rige_desde_mal_digitado()
    {
        var m = await Preparar("vp-corr");
        var (p, col) = await PlusMonetario(m);
        var inicio = Hoy.AddDays(2);
        var errado = inicio.AddYears(1);
        var correcto = inicio.AddMonths(1);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, inicio, V(col, "1000"));
        await CapturarOk(m.Cfg, m.Plaza, p.Id, errado, V(col, "2000"));
        var v1 = (await Filas(m.Plaza))[0].Id;
        var v2 = (await Filas(m.Plaza))[1].Id;
        Assert.Equal(errado, (await Filas(m.Plaza))[0].Hasta);

        // Con V2 abierta, la fecha correcta es anterior a su inicio: 400 como siempre.
        await Error(await Capturar(m.Cfg, m.Plaza, p.Id, correcto, V(col, "2500")), HttpStatusCode.BadRequest, "fecha_invalida");

        // Se anula V2 y se captura de nuevo desde la fecha correcta: V1 se adelanta a ella.
        Assert.Equal(HttpStatusCode.NoContent, (await Cerrar(m.Cfg, m.Plaza, p.Id, v2, errado)).StatusCode);
        // No antes (ni en) el inicio de V1.
        var e = await Error(await Capturar(m.Cfg, m.Plaza, p.Id, inicio, V(col, "2000")), HttpStatusCode.BadRequest, "fecha_invalida");
        Assert.True(e.GetProperty("errores").TryGetProperty("valores[0]", out _));
        await CapturarOk(m.Cfg, m.Plaza, p.Id, correcto, V(col, "2000"));

        var filas = await Filas(m.Plaza);
        Assert.Equal(3, filas.Count);
        var f1 = filas.Single(f => f.Id == v1);
        Assert.Equal(correcto, f1.Hasta);
        Assert.Equal(m.CfgId, f1.CerradoPor);
        Assert.Null(filas.Single(f => f.Id != v1 && f.Id != v2).Hasta);
        Assert.Equal(1000m, (await Servicio(m.Inst, m.Plaza, p.Id, correcto.AddDays(-1)))!.MontoFijo);
        Assert.Equal(2000m, (await Servicio(m.Inst, m.Plaza, p.Id, inicio.AddMonths(2)))!.MontoFijo);
    }

    [Fact]
    public async Task cerrar_de_nuevo_adelanta_un_cierre_futuro()
    {
        var m = await Preparar("vp-adel");
        var (p, col) = await PlusMonetario(m);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1000"));
        var valor = (await Filas(m.Plaza)).Single().Id;
        Assert.Equal(HttpStatusCode.NoContent, (await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(30))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(10))).StatusCode);
        Assert.Equal(Hoy.AddDays(10), (await Filas(m.Plaza)).Single().Hasta);

        // Ni posponer, ni repetir, ni antes del inicio.
        await Error(await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(20)), HttpStatusCode.Conflict, "valor_cerrado");
        await Error(await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(10)), HttpStatusCode.Conflict, "valor_cerrado");
        await Error(await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(-1)), HttpStatusCode.Conflict, "valor_cerrado");
        Assert.Equal(Hoy.AddDays(10), (await Filas(m.Plaza)).Single().Hasta);

        await using var db = m.D.Admin();
        Assert.Equal(2, await db.Bitacora.CountAsync(b => b.InstitucionId == m.Inst && b.Accion == "puesto_plus_valor_cerrado"));
    }

    [Fact]
    public async Task cerrar_de_nuevo_no_toca_un_cierre_pasado_409()
    {
        var m = await Preparar("vp-pasado");
        var (p, col) = await PlusMonetario(m);
        // Un valor que ya rigio y termino: se siembra directo (la API no deja capturar antes de la asignacion).
        long valor;
        await using (var cn = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await cn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                @"INSERT INTO planilla.valor_plus_puesto (institucion_id, plus_puesto_id, columna_id, valor_numero, vigente_desde,
                    vigente_hasta, registrado_por, registrado_en, cerrado_por, cerrado_en)
                  SELECT pp.institucion_id, pp.id, @c, 1000, @d, @h, 1, now(), 1, now()
                  FROM planilla.plus_puesto pp WHERE pp.plaza_id = @z AND pp.plus_id = @p AND pp.retirado_en IS NULL
                  RETURNING id", cn);
            cmd.Parameters.AddWithValue("c", col);
            cmd.Parameters.AddWithValue("d", Hoy.AddDays(-60));
            cmd.Parameters.AddWithValue("h", Hoy.AddDays(-10));
            cmd.Parameters.AddWithValue("z", m.Plaza);
            cmd.Parameters.AddWithValue("p", p.Id);
            valor = (long)(await cmd.ExecuteScalarAsync())!;
        }

        await Error(await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(-20)), HttpStatusCode.Conflict, "valor_cerrado");
        var f = (await Filas(m.Plaza)).Single();
        Assert.Equal(Hoy.AddDays(-10), f.Hasta);
        Assert.Equal(1L, f.CerradoPor);
    }

    [Fact]
    public async Task retirar_el_plus_del_puesto_cierra_sus_valores_abiertos()
    {
        var m = await Preparar("vp-retiro");
        var (p, col) = await PlusMonetario(m);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "1000"));
        await Quitar(m.Gestor, m.Plaza, p.Id);

        var f = (await Filas(m.Plaza)).Single();
        Assert.Equal(Hoy, f.Hasta);
        Assert.Equal(m.GestorId, f.CerradoPor);

        await Asignar(m.Gestor, m.Plaza, p.Id);
        Assert.Equal(EstadoPlusPuesto.SinValores, (await Servicio(m.Inst, m.Plaza, p.Id, Hoy))!.Estado);
        Assert.Equal(EstadoPlusPuesto.SinValores, (await Servicio(m.Inst, m.Plaza, p.Id, Hoy.AddDays(30)))!.Estado);
    }

    [Fact]
    public async Task retirar_con_valor_futuro_lo_anula()
    {
        var m = await Preparar("vp-retfut");
        var p = await CrearPlus(m.Cfg);
        var cols = await Estructura(m.Cfg, p.Id, Col("A", "Monetario"), Col("B", "Monetario"));
        await Asignar(m.Gestor, m.Plaza, p.Id);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(30), V(cols[0].Id, "1000"));
        await Quitar(m.Gestor, m.Plaza, p.Id);
        var f = (await Filas(m.Plaza)).Single();
        Assert.Equal(Hoy.AddDays(30), f.Desde);
        Assert.Equal(Hoy.AddDays(30), f.Hasta);
        Assert.Equal(m.GestorId, f.CerradoPor);

        // Lo mismo retirando la columna por la estructura.
        await Asignar(m.Gestor, m.Plaza, p.Id);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(30), V(cols[1].Id, "500"));
        Assert.Equal(HttpStatusCode.OK, (await PutEstructura(m.Cfg, p.Id, Col("A", "Monetario", cols[0].Id))).StatusCode);
        var g = (await Filas(m.Plaza)).Single(x => x.ColumnaId == cols[1].Id);
        Assert.Equal(Hoy.AddDays(30), g.Desde);
        Assert.Equal(Hoy.AddDays(30), g.Hasta);
        Assert.Equal(m.CfgId, g.CerradoPor);
    }

    [Fact]
    public async Task retiro_del_plus_y_guardado_de_estructura_simultaneos_no_se_interbloquean()
    {
        var m = await Preparar("vp-dead", concurrente: true);
        var p = await CrearPlus(m.Cfg);
        for (var ronda = 0; ronda < 10; ronda++)
        {
            var cols = await Estructura(m.Cfg, p.Id, [.. Enumerable.Range(0, 6).Select(i => Col($"R{ronda}C{i}", "Monetario"))]);
            await Asignar(m.Gestor, m.Plaza, p.Id);
            await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, [.. cols.Select((c, i) => V(c.Id, (100 + i).ToString()))]);

            var respuestas = await Task.WhenAll(PutResoluciones(m.Gestor, m.Plaza, p.Id, true), PutEstructura(m.Cfg, p.Id));
            Assert.True(respuestas[0].StatusCode == HttpStatusCode.NoContent, $"ronda {ronda} quitar: {(int)respuestas[0].StatusCode} {await respuestas[0].Content.ReadAsStringAsync()}");
            Assert.True(respuestas[1].StatusCode == HttpStatusCode.OK, $"ronda {ronda} estructura: {(int)respuestas[1].StatusCode} {await respuestas[1].Content.ReadAsStringAsync()}");
            Assert.DoesNotContain(await Filas(m.Plaza), f => f.Hasta is null);
        }
    }

    [Fact]
    public async Task renombrar_una_columna_conserva_sus_valores_y_retirarla_deja_de_contarla()
    {
        var m = await Preparar("vp-renom");
        var p = await CrearPlus(m.Cfg);
        var cols = await Estructura(m.Cfg, p.Id, Col("A", "Monetario"), Col("B", "Monetario"));
        await Asignar(m.Gestor, m.Plaza, p.Id);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(cols[0].Id, "10000"), V(cols[1].Id, "5000"));
        Assert.Equal(15_000m, (await Servicio(m.Inst, m.Plaza, p.Id, Hoy))!.MontoFijo);

        var renombradas = await Estructura(m.Cfg, p.Id, Col("A renombrada", "Monetario", cols[0].Id), Col("B", "Monetario", cols[1].Id));
        Assert.Equal(cols[0].Id, renombradas[0].Id);
        Assert.Equal("A renombrada", renombradas[0].Nombre);
        Assert.Equal(15_000m, (await Servicio(m.Inst, m.Plaza, p.Id, Hoy))!.MontoFijo);

        await Estructura(m.Cfg, p.Id, Col("A renombrada", "Monetario", cols[0].Id));
        Assert.Equal(10_000m, (await Servicio(m.Inst, m.Plaza, p.Id, Hoy))!.MontoFijo);
        var b = (await Filas(m.Plaza)).Single(f => f.ColumnaId == cols[1].Id);
        Assert.Equal(Hoy, b.Hasta);
        Assert.Equal(m.CfgId, b.CerradoPor);
        Assert.Null((await Filas(m.Plaza)).Single(f => f.ColumnaId == cols[0].Id).Hasta);
    }

    [Fact]
    public async Task otra_institucion_no_ve_ni_cambia_valores()
    {
        var a = await Preparar("vp-ais-a");
        var b = await Preparar("vp-ais-b");
        var (p, col) = await PlusMonetario(a);
        await CapturarOk(a.Cfg, a.Plaza, p.Id, Hoy, V(col, "1000"));
        var antes = await Filas(a.Plaza);

        Assert.Equal(HttpStatusCode.NotFound, (await Capturar(b.Cfg, a.Plaza, p.Id, Hoy.AddDays(1), V(col, "2000"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Cerrar(b.Cfg, a.Plaza, p.Id, antes[0].Id, Hoy.AddDays(1))).StatusCode);
        Assert.Equal(antes, await Filas(a.Plaza));
    }

    [Fact]
    public async Task la_bitacora_lleva_solo_ids()
    {
        var m = await Preparar("vp-bit");
        var (p, col) = await PlusMonetario(m);
        await CapturarOk(m.Cfg, m.Plaza, p.Id, Hoy, V(col, "77123.45"));
        var valor = (await Filas(m.Plaza)).Single().Id;
        Assert.Equal(HttpStatusCode.NoContent, (await Cerrar(m.Cfg, m.Plaza, p.Id, valor, Hoy.AddDays(3))).StatusCode);

        await using var db = m.D.Admin();
        var entradas = await db.Bitacora.AsNoTracking()
            .Where(x => x.InstitucionId == m.Inst && (x.Accion == "puesto_plus_valor_registrado" || x.Accion == "puesto_plus_valor_cerrado"))
            .ToListAsync();
        Assert.Equal(new[] { "puesto_plus_valor_cerrado", "puesto_plus_valor_registrado" }, entradas.Select(x => x.Accion).Order(StringComparer.Ordinal));
        Assert.All(entradas, x =>
        {
            Assert.Equal("plaza", x.Entidad);
            Assert.Equal(m.Plaza.ToString(), x.EntidadId);
            Assert.DoesNotContain("77123", x.ValorAnterior ?? "");
            Assert.DoesNotContain("77123", x.ValorNuevo ?? "");
        });
        Assert.Contains(valor.ToString(), entradas.Single(x => x.Accion == "puesto_plus_valor_registrado").ValorAnterior);
    }

    [Fact]
    public async Task capturas_simultaneas_dejan_un_solo_valor_abierto()
    {
        var m = await Preparar("vp-simul", concurrente: true);
        var (p, col) = await PlusMonetario(m);
        var respuestas = await Task.WhenAll(Enumerable.Range(1, 8)
            .Select(i => Capturar(m.Cfg, m.Plaza, p.Id, Hoy.AddDays(i), V(col, (1000 + i).ToString()))));
        foreach (var r in respuestas)
            Assert.True(r.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.BadRequest, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        Assert.Contains(respuestas, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(await Filas(m.Plaza), f => f.Hasta is null);
    }
}
