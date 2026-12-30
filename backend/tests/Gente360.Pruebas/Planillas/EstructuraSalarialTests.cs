using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Pluses;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 34 T4: servicio de lectura IEstructuraSalarial. La base sale solo de IEscalaSalarial (doble por categoria o el registro real,
/// que sin una escala aprobada devuelve null). Montaje: categoria, clase y plaza por el contexto admin; plus, columna, asignacion y valores por SQL con el rol de la app.
/// Las asignaciones se siembran con asignado_en 30 dias atras para que existan en las fechas anteriores a hoy.
/// </summary>
public class EstructuraSalarialTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly DatosTenant _d = new(pg);
    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));

    private sealed class EscalaPorCategoria(Dictionary<long, MontoEscala> montos) : IEscalaSalarial
    {
        public Task<MontoEscala?> MontoAprobadoAsync(long inst, long categoriaSalarialId, DateOnly fecha, CancellationToken ct) =>
            Task.FromResult(montos.GetValueOrDefault(categoriaSalarialId));
    }

    private static MontoEscala Monto(decimal m, TipoCategoriaSalarial t = TipoCategoriaSalarial.BaseMasPluses) => new(m, t, new DateOnly(2020, 1, 1));

    private async Task<T> ConServicio<T>(long inst, Func<IEstructuraSalarial, Task<T>> uso, IEscalaSalarial? escala = null)
    {
        await using var fabrica = new FabricaApi(pg.CadenaApp);
        await using var app = escala is null
            ? (WebApplicationFactory<Program>)fabrica
            : fabrica.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped(_ => escala)));
        using var scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
        return await uso(scope.ServiceProvider.GetRequiredService<IEstructuraSalarial>());
    }

    private async Task<NpgsqlConnection> Conexion(long inst)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", inst.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    private async Task<long> Categoria(long inst, TipoCategoriaSalarial tipo = TipoCategoriaSalarial.BaseMasPluses)
    {
        await using var db = _d.Admin();
        var c = new CategoriaSalarial { InstitucionId = inst, CodigoCategoria = "K" + Guid.NewGuid().ToString("N")[..8], Tipo = tipo };
        db.CategoriasSalariales.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    private async Task<long> Clase(long inst, long? categoria)
    {
        await using var db = _d.Admin();
        var c = new ClasePuesto { InstitucionId = inst, Codigo = "CL" + Guid.NewGuid().ToString("N")[..8], Nombre = "Clase", Estrato = "Profesional", CategoriaSalarialId = categoria };
        db.ClasesPuesto.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    private async Task<long> Plaza(long inst, long? categoria = null, long? clase = null)
    {
        await using var db = _d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = "P-" + Guid.NewGuid().ToString("N")[..8], Clase = "C", Jornada = "TC", Condicion = Condicion.Propiedad,
            Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow, CategoriaSalarialId = categoria, ClaseDePuestoId = clase,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> Escalar(NpgsqlCommand cmd) => (long)(await cmd.ExecuteScalarAsync())!;

    private async Task<long> Plus(long inst, string tipo = "Cantidad")
    {
        await using var cn = await Conexion(inst);
        await using var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, creado_por, creado_en)
              VALUES (@i, @c, 'Plus ' || @c, @t, true, 1, now()) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("c", "ES_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant());
        cmd.Parameters.AddWithValue("t", tipo);
        return await Escalar(cmd);
    }

    private async Task<long> Columna(long inst, long plus, string tipoDato, int orden = 1, bool retirada = false)
    {
        await using var cn = await Conexion(inst);
        await using var cmd = new NpgsqlCommand(
            $@"INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden, retirada_en)
              VALUES (@i, @p, 'Col ' || @o, @t, @o, {(retirada ? "now()" : "NULL")}) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("p", plus);
        cmd.Parameters.AddWithValue("t", tipoDato);
        cmd.Parameters.AddWithValue("o", orden);
        return await Escalar(cmd);
    }

    private async Task<long> Asignar(long inst, long plaza, long plus, bool retirado = false)
    {
        await using var cn = await Conexion(inst);
        await using var cmd = new NpgsqlCommand(
            $@"INSERT INTO planilla.plus_puesto (institucion_id, plaza_id, plus_id, asignado_en, observacion_asignacion, retirado_en, retirado_por, observacion_retiro)
              VALUES (@i, @z, @p, now() - interval '30 days', 'Resolucion', {(retirado ? "now(), 1, 'Retiro'" : "NULL, NULL, NULL")}) RETURNING id", cn);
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

    /// <summary>Plus + columna + asignacion + un valor abierto desde hace 10 dias; devuelve (plus, asignacion, columna).</summary>
    private async Task<(long Plus, long Asig, long Col)> PlusConValor(long inst, long plaza, string tipoDato, decimal numero, string? modo = null, string tipo = "Cantidad")
    {
        var plus = await Plus(inst, tipo);
        var col = await Columna(inst, plus, tipoDato);
        var asig = await Asignar(inst, plaza, plus);
        await Valor(inst, asig, col, Hoy.AddDays(-10), null, numero, modo);
        return (plus, asig, col);
    }

    [Fact]
    public async Task porcentaje_65_sobre_base_1250000_da_812500_y_sin_escala_es_SinEscala()
    {
        var inst = await _d.Institucion("es-pct");
        var cat = await Categoria(inst);
        var plaza = await Plaza(inst, cat);
        var p = await PlusConValor(inst, plaza, "MontoOPorcentaje", 65m, "Porcentaje");
        var escala = new EscalaPorCategoria(new() { [cat] = Monto(1_250_000m) });

        var r = await ConServicio(inst, s => s.PlusDelPuestoAsync(inst, plaza, p.Plus, Hoy, default), escala);
        Assert.Equal((EstadoPlusPuesto.Calculado, 812_500.00m, (decimal?)null), (r!.Estado, r.MontoFijo, r.MontoPorUnidad));

        var sin = await ConServicio(inst, s => s.PlusDelPuestoAsync(inst, plaza, p.Plus, Hoy, default));
        Assert.Equal((EstadoPlusPuesto.SinEscala, (decimal?)null, (decimal?)null), (sin!.Estado, sin.MontoFijo, sin.MontoPorUnidad));
        var e = await ConServicio(inst, s => s.PuestoAsync(inst, plaza, Hoy, default));
        Assert.Equal(EstadoBase.SinEscala, e.Base.Estado);
    }

    [Fact]
    public async Task la_categoria_de_la_plaza_manda_sobre_la_de_la_clase()
    {
        var inst = await _d.Institucion("es-cat");
        var catClase = await Categoria(inst);
        var catPlaza = await Categoria(inst);
        var clase = await Clase(inst, catClase);
        var plaza = await Plaza(inst, catPlaza, clase);
        var escala = new EscalaPorCategoria(new() { [catClase] = Monto(900_000m), [catPlaza] = Monto(1_250_000m) });
        Assert.Equal(1_250_000m, (await ConServicio(inst, s => s.PuestoAsync(inst, plaza, Hoy, default), escala)).Base.Monto);

        var soloClase = await Plaza(inst, null, clase);
        var e = await ConServicio(inst, s => s.PuestoAsync(inst, soloClase, Hoy, default), escala);
        Assert.Equal((EstadoBase.Disponible, (long?)catClase, 900_000m), (e.Base.Estado, e.Base.CategoriaSalarialId, e.Base.Monto));
    }

    [Fact]
    public async Task sin_categoria_ni_en_plaza_ni_en_clase()
    {
        var inst = await _d.Institucion("es-sincat");
        var clase = await Clase(inst, null);
        var plaza = await Plaza(inst, null, clase);
        var p = await PlusConValor(inst, plaza, "Monetario", 40_000m);

        var e = await ConServicio(inst, s => s.PuestoAsync(inst, plaza, Hoy, default));
        Assert.Equal(new BasePuesto(EstadoBase.SinCategoria, null, null, null), e.Base);
        Assert.Null(e.TotalFijo);
        var plus = Assert.Single(e.Pluses);
        Assert.Equal((EstadoPlusPuesto.Calculado, 40_000m), (plus.Resultado.Estado, plus.Resultado.MontoFijo));
        Assert.Equal(p.Plus, plus.PlusId);
    }

    [Fact]
    public async Task total_fijo_suma_base_y_fijos()
    {
        var inst = await _d.Institucion("es-total");
        var cat = await Categoria(inst);
        var plaza = await Plaza(inst, cat);
        await PlusConValor(inst, plaza, "Monetario", 40_000m);
        await PlusConValor(inst, plaza, "MontoOPorcentaje", 10m, "Porcentaje");
        await PlusConValor(inst, plaza, "CantidadDeMontoOPorcentaje", 18_000m, "Monto");
        var escala = new EscalaPorCategoria(new() { [cat] = Monto(1_000_000m) });

        var e = await ConServicio(inst, s => s.PuestoAsync(inst, plaza, Hoy, default), escala);
        Assert.Equal(3, e.Pluses.Count);
        Assert.Equal(1_140_000m, e.TotalFijo);
        Assert.Contains(e.Pluses, x => x.Resultado.Estado == EstadoPlusPuesto.SegunPersona && x.Resultado.MontoPorUnidad == 18_000m);
    }

    [Fact]
    public async Task escala_global_marca_los_pluses_y_el_total_es_el_monto_global()
    {
        var inst = await _d.Institucion("es-global");
        var cat = await Categoria(inst, TipoCategoriaSalarial.Global);
        var plaza = await Plaza(inst, cat);
        await PlusConValor(inst, plaza, "Monetario", 40_000m);
        await PlusConValor(inst, plaza, "Monetario", 10_000m);
        var escala = new EscalaPorCategoria(new() { [cat] = Monto(2_100_000m, TipoCategoriaSalarial.Global) });

        var e = await ConServicio(inst, s => s.PuestoAsync(inst, plaza, Hoy, default), escala);
        Assert.Equal(EsquemaSalarial.Global, e.Base.Esquema);
        Assert.All(e.Pluses, x => Assert.Equal(EstadoPlusPuesto.NoAplicaSalarioGlobal, x.Resultado.Estado));
        Assert.Equal(2_100_000m, e.TotalFijo);
    }

    [Fact]
    public async Task plus_de_puntos_se_lee_SegunCarrera()
    {
        var inst = await _d.Institucion("es-puntos");
        var cat = await Categoria(inst);
        var plaza = await Plaza(inst, cat);
        var p = await PlusConValor(inst, plaza, "Numerico", 5m, tipo: "Puntos");
        var escala = new EscalaPorCategoria(new() { [cat] = Monto(1_000_000m) });

        var r = await ConServicio(inst, s => s.PlusDelPuestoAsync(inst, plaza, p.Plus, Hoy, default), escala);
        Assert.Equal((EstadoPlusPuesto.SegunCarrera, (decimal?)null, (decimal?)null), (r!.Estado, r.MontoFijo, r.MontoPorUnidad));
    }

    [Fact]
    public async Task columna_retirada_y_plus_retirado_dejan_de_contar()
    {
        var inst = await _d.Institucion("es-retiro");
        var cat = await Categoria(inst);
        var plaza = await Plaza(inst, cat);
        var escala = new EscalaPorCategoria(new() { [cat] = Monto(1_000_000m) });

        // plus con dos columnas; una retirada ahora: no aparece ni suma
        var plus = await Plus(inst);
        var vigente = await Columna(inst, plus, "Monetario", 1);
        var retirada = await Columna(inst, plus, "Monetario", 2, retirada: true);
        var asig = await Asignar(inst, plaza, plus);
        await Valor(inst, asig, vigente, Hoy.AddDays(-10), null, 40_000m);
        await Valor(inst, asig, retirada, Hoy.AddDays(-10), null, 7_000m);
        var e = await ConServicio(inst, s => s.PuestoAsync(inst, plaza, Hoy, default), escala);
        var uno = Assert.Single(e.Pluses);
        Assert.Equal(vigente, Assert.Single(uno.Columnas).ColumnaId);
        Assert.Equal(40_000m, uno.Resultado.MontoFijo);

        // plus con la asignacion retirada ahora: no se lista y el servicio devuelve null
        var plus2 = await Plus(inst);
        var col2 = await Columna(inst, plus2, "Monetario");
        var asig2 = await Asignar(inst, plaza, plus2, retirado: true);
        await Valor(inst, asig2, col2, Hoy.AddDays(-10), null, 5_000m);
        e = await ConServicio(inst, s => s.PuestoAsync(inst, plaza, Hoy, default), escala);
        Assert.DoesNotContain(e.Pluses, x => x.PlusId == plus2);
        Assert.Null(await ConServicio(inst, s => s.PlusDelPuestoAsync(inst, plaza, plus2, Hoy, default), escala));
    }

    [Fact]
    public async Task la_fecha_elige_el_valor_que_rige()
    {
        var inst = await _d.Institucion("es-fecha");
        var cat = await Categoria(inst);
        var plaza = await Plaza(inst, cat);
        var escala = new EscalaPorCategoria(new() { [cat] = Monto(1_000_000m) });
        var plus = await Plus(inst);
        var col = await Columna(inst, plus, "Monetario", 1);
        var futura = await Columna(inst, plus, "Monetario", 2);
        var asig = await Asignar(inst, plaza, plus);
        await Valor(inst, asig, col, Hoy.AddDays(-20), Hoy, 30_000m);
        await Valor(inst, asig, col, Hoy, null, 35_000m);
        await Valor(inst, asig, futura, Hoy.AddDays(5), null, 1_000m);

        async Task<decimal?> Fijo(DateOnly f) =>
            (await ConServicio(inst, s => s.PlusDelPuestoAsync(inst, plaza, plus, f, default), escala))!.MontoFijo;
        Assert.Equal(30_000m, await Fijo(Hoy.AddDays(-1)));
        Assert.Equal(35_000m, await Fijo(Hoy));
        Assert.Equal(35_000m, await Fijo(Hoy.AddDays(4)));
        Assert.Equal(36_000m, await Fijo(Hoy.AddDays(5)));
    }

    [Fact]
    public async Task un_valor_anulado_nunca_cuenta()
    {
        var inst = await _d.Institucion("es-anulado");
        var cat = await Categoria(inst);
        var plaza = await Plaza(inst, cat);
        var plus = await Plus(inst);
        var col = await Columna(inst, plus, "Monetario");
        var asig = await Asignar(inst, plaza, plus);
        await Valor(inst, asig, col, Hoy, Hoy, 50_000m);

        var r = await ConServicio(inst, s => s.PlusDelPuestoAsync(inst, plaza, plus, Hoy, default));
        Assert.Equal(EstadoPlusPuesto.SinValores, r!.Estado);
    }

    [Fact]
    public async Task categoria_global_sin_escala_marca_NoAplicaSalarioGlobal()
    {
        var inst = await _d.Institucion("es-globalsin");
        var cat = await Categoria(inst, TipoCategoriaSalarial.Global);
        var plaza = await Plaza(inst, cat);
        await PlusConValor(inst, plaza, "Monetario", 40_000m);

        var e = await ConServicio(inst, s => s.PuestoAsync(inst, plaza, Hoy, default));
        Assert.Equal(new BasePuesto(EstadoBase.SinEscala, cat, EsquemaSalarial.Global, null), e.Base);
        Assert.All(e.Pluses, x => Assert.Equal(EstadoPlusPuesto.NoAplicaSalarioGlobal, x.Resultado.Estado));
        Assert.Null(e.TotalFijo);
    }

    [Fact]
    public async Task plus_solo_informativo_no_suma_al_total()
    {
        var inst = await _d.Institucion("es-info");
        var cat = await Categoria(inst);
        var plaza = await Plaza(inst, cat);
        await PlusConValor(inst, plaza, "Monetario", 40_000m);
        var b = await PlusConValor(inst, plaza, "Numerico", 99m);
        var escala = new EscalaPorCategoria(new() { [cat] = Monto(1_000_000m) });

        var e = await ConServicio(inst, s => s.PuestoAsync(inst, plaza, Hoy, default), escala);
        var info = Assert.Single(e.Pluses, x => x.PlusId == b.Plus).Resultado;
        Assert.Equal((EstadoPlusPuesto.SoloInformativo, (decimal?)null, (decimal?)null), (info.Estado, info.MontoFijo, info.MontoPorUnidad));
        Assert.Equal(1_040_000m, e.TotalFijo);
    }

    [Fact]
    public async Task plaza_inexistente_o_de_otra_institucion_no_trae_nada()
    {
        var a = await _d.Institucion("es-inst-a");
        var b = await _d.Institucion("es-inst-b");
        var cat = await Categoria(a);
        var plaza = await Plaza(a, cat);
        await PlusConValor(a, plaza, "Monetario", 40_000m);
        var escala = new EscalaPorCategoria(new() { [cat] = Monto(1_000_000m) });

        var e = await ConServicio(b, s => s.PuestoAsync(b, plaza, Hoy, default), escala);
        Assert.Equal(new BasePuesto(EstadoBase.SinCategoria, null, null, null), e.Base);
        Assert.Empty(e.Pluses);
        Assert.Null(e.TotalFijo);
    }
}
