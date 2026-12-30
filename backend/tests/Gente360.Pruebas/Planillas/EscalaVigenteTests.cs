using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Planillas.Escala;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>Inc 32: lectura de la escala aprobada vigente (monto por fecha) y copia al catalogo de categorias.</summary>
public class EscalaVigenteTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Cod(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private sealed class BitacoraFalsa : IBitacoraServicio
    {
        public List<(string Accion, string? Json)> Filas { get; } = [];
        public Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior = null, CancellationToken ct = default)
        { Filas.Add((accion, valorAnterior)); return Task.CompletedTask; }
        public Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior, string? valorNuevo, CancellationToken ct = default)
        { Filas.Add((accion, valorAnterior)); return Task.CompletedTask; }
    }

    private async Task<(long Inst, long U)> Mundo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(Cod("VIG"));
        var u = await d.Usuario(inst, $"v{Guid.NewGuid():N}@e.test", true);
        return (inst, u);
    }

    private async Task<long> Admin(string sql, params (string, object?)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        var r = await cmd.ExecuteScalarAsync();
        return r is null or DBNull ? 0 : Convert.ToInt64(r);
    }

    private Task<long> Cat(long inst, string tipo, decimal? basem, decimal? global = null) =>
        Admin(@"INSERT INTO categoria_salarial (institucion_id, codigo_categoria, tipo, salario_base, monto_global, vigente_desde, activo, profesional)
            VALUES (@i, @c, @t, @b, @g, '2020-01-01', true, false) RETURNING id",
            ("i", inst), ("c", Cod("CAT")), ("t", tipo), ("b", basem), ("g", global));

    /// <summary>Linea de siembra: tipo, montos y si esta retirada.</summary>
    private sealed record L(long Cat, string Tipo, decimal? Base, decimal? Global = null, bool Retirada = false);

    /// <summary>Inserta una escala en el estado dado con sus lineas (triggers de inmutabilidad apagados solo en esta sesion).</summary>
    private async Task<long> Escala(long inst, long creada, int numero, string estado, string fecha, params L[] lineas)
    {
        var d = new DatosTenant(pg);
        var u2 = await d.Usuario(inst, $"b{Guid.NewGuid():N}@e.test", true);
        var u3 = await d.Usuario(inst, $"c{Guid.NewGuid():N}@e.test", true);
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
        var resuelta = estado is "Aprobada" or "Rechazada";
        var enviada = estado != "Borrador" && estado != "Anulada";
        await using var c1 = new NpgsqlCommand($@"INSERT INTO planilla.escala_salarial
            (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, creada_por, creada_en, enviada_por, enviada_en, resuelta_por, resuelta_en, motivo_rechazo, anulada_por, anulada_en)
            VALUES (@i, @n, @s, @f::date, false, @c, now(), {(enviada ? "@v" : "NULL")}, {(enviada ? "now()" : "NULL")}, {(resuelta ? "@r" : "NULL")}, {(resuelta ? "now()" : "NULL")},
                    {(estado == "Rechazada" ? "'no'" : "NULL")}, {(estado == "Anulada" ? "@c" : "NULL")}, {(estado == "Anulada" ? "now()" : "NULL")}) RETURNING id", cn);
        c1.Parameters.AddWithValue("i", inst); c1.Parameters.AddWithValue("n", numero); c1.Parameters.AddWithValue("s", estado);
        c1.Parameters.AddWithValue("f", fecha); c1.Parameters.AddWithValue("c", creada);
        c1.Parameters.AddWithValue("v", u2); c1.Parameters.AddWithValue("r", u3);
        var id = (long)(await c1.ExecuteScalarAsync())!;
        foreach (var l in lineas)
        {
            await using var c2 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial_linea
                (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, monto_base, monto_global, ajustada_a_mano, retirada_en)
                VALUES (@i,@e,@c,false,@t,@b,@g,false, CASE WHEN @x THEN now() ELSE NULL END)", cn);
            c2.Parameters.AddWithValue("i", inst); c2.Parameters.AddWithValue("e", id); c2.Parameters.AddWithValue("c", l.Cat);
            c2.Parameters.AddWithValue("t", l.Tipo); c2.Parameters.AddWithValue("b", (object?)l.Base ?? DBNull.Value);
            c2.Parameters.AddWithValue("g", (object?)l.Global ?? DBNull.Value); c2.Parameters.AddWithValue("x", l.Retirada);
            await c2.ExecuteNonQueryAsync();
        }
        return id;
    }

    private async Task<T> Leer<T>(long inst, Func<EscalaSalarialAprobada, Task<T>> f)
    {
        await using var p = pg.CrearPlanillasApp(new ContextoPrueba { InstitucionId = inst });
        return await f(new EscalaSalarialAprobada(p));
    }

    private async Task<int> Copiar(long inst, DateOnly hoy, BitacoraFalsa b)
    {
        var ctx = new ContextoPrueba { InstitucionId = inst };
        await using var g = pg.CrearContextoApp(ctx);
        await using var p = pg.CrearPlanillasApp(ctx);
        return await new CopiadorEscalaCatalogo(g, p, b).CopiarVigenteAsync(inst, hoy, default);
    }

    private async Task<(decimal? Base, decimal? Global, string? Res)> Catalogo(long inst, long cat)
    {
        await using var g = pg.CrearContextoApp(new ContextoPrueba { InstitucionId = inst });
        var c = await g.CategoriasSalariales.AsNoTracking().SingleAsync(x => x.Id == cat);
        return (c.SalarioBase, c.MontoGlobal, c.ResolucionEscala);
    }

    [Fact]
    public async Task Sin_escala_aprobada_devuelve_null()
    {
        var m = await Mundo();
        var c = await Cat(m.Inst, "BaseMasPluses", 100m);
        Assert.Null(await Leer(m.Inst, s => s.MontoAprobadoAsync(m.Inst, c, new DateOnly(2027, 1, 1), default)));
        Assert.False(await Leer(m.Inst, s => s.HayAlgunaAsync(m.Inst, default)));
    }

    [Fact]
    public async Task Devuelve_la_ultima_aprobada_con_fecha_alcanzada()
    {
        var m = await Mundo();
        var c = await Cat(m.Inst, "BaseMasPluses", 1m);
        await Escala(m.Inst, m.U, 1, "Aprobada", "2027-01-01", new L(c, "BaseMasPluses", 500000m));
        await Escala(m.Inst, m.U, 2, "Aprobada", "2027-07-01", new L(c, "BaseMasPluses", 520000m));
        var r1 = await Leer(m.Inst, s => s.MontoAprobadoAsync(m.Inst, c, new DateOnly(2027, 3, 15), default));
        Assert.Equal(500000m, r1!.Monto);
        Assert.Equal(new DateOnly(2027, 1, 1), r1.VigenteDesde);
        var r2 = await Leer(m.Inst, s => s.MontoAprobadoAsync(m.Inst, c, new DateOnly(2027, 7, 1), default));
        Assert.Equal(520000m, r2!.Monto);
        Assert.Null(await Leer(m.Inst, s => s.MontoAprobadoAsync(m.Inst, c, new DateOnly(2026, 12, 31), default)));
    }

    [Fact]
    public async Task Ignora_borradores_rechazadas_y_anuladas()
    {
        var m = await Mundo();
        var c = await Cat(m.Inst, "BaseMasPluses", 1m);
        await Escala(m.Inst, m.U, 1, "Borrador", "2027-01-01", new L(c, "BaseMasPluses", 1m));
        await Escala(m.Inst, m.U, 2, "Rechazada", "2027-01-01", new L(c, "BaseMasPluses", 2m));
        await Escala(m.Inst, m.U, 3, "Anulada", "2027-01-01", new L(c, "BaseMasPluses", 3m));
        Assert.Null(await Leer(m.Inst, s => s.MontoAprobadoAsync(m.Inst, c, new DateOnly(2027, 6, 1), default)));
        Assert.False(await Leer(m.Inst, s => s.HayAlgunaAsync(m.Inst, default)));
        Assert.Equal(0, await Copiar(m.Inst, new DateOnly(2027, 6, 1), new BitacoraFalsa()));
    }

    [Fact]
    public async Task Categoria_global_devuelve_monto_global()
    {
        var m = await Mundo();
        var c = await Cat(m.Inst, "BaseMasPluses", 111m); // el catalogo hoy dice otro tipo
        await Escala(m.Inst, m.U, 1, "Aprobada", "2027-01-01", new L(c, "Global", 300000m, 1200000m));
        var r = await Leer(m.Inst, s => s.MontoAprobadoAsync(m.Inst, c, new DateOnly(2027, 2, 1), default));
        Assert.Equal(TipoCategoriaSalarial.Global, r!.Tipo);
        Assert.Equal(1200000m, r.Monto);
    }

    [Fact]
    public async Task Categoria_sin_linea_en_la_escala_devuelve_null()
    {
        var m = await Mundo();
        var a = await Cat(m.Inst, "BaseMasPluses", 1m);
        var b = await Cat(m.Inst, "BaseMasPluses", 1m);
        await Escala(m.Inst, m.U, 1, "Aprobada", "2027-01-01", new L(a, "BaseMasPluses", 500000m));
        Assert.Null(await Leer(m.Inst, s => s.MontoAprobadoAsync(m.Inst, b, new DateOnly(2027, 2, 1), default)));
    }

    [Fact]
    public async Task Linea_retirada_de_una_escala_aprobada_se_ignora_en_lectura_y_copia()
    {
        var m = await Mundo();
        var viva = await Cat(m.Inst, "BaseMasPluses", 1m);
        var retirada = await Cat(m.Inst, "BaseMasPluses", 7m);
        await Escala(m.Inst, m.U, 1, "Aprobada", "2027-01-01", new L(viva, "BaseMasPluses", 500000m), new L(retirada, "BaseMasPluses", 999999m, null, true));
        Assert.Null(await Leer(m.Inst, s => s.MontoAprobadoAsync(m.Inst, retirada, new DateOnly(2027, 2, 1), default)));
        Assert.Equal(500000m, (await Leer(m.Inst, s => s.MontoAprobadoAsync(m.Inst, viva, new DateOnly(2027, 2, 1), default)))!.Monto);
        var b = new BitacoraFalsa();
        Assert.Equal(1, await Copiar(m.Inst, new DateOnly(2027, 2, 1), b));
        Assert.Equal(7m, (await Catalogo(m.Inst, retirada)).Base); // intacta
        Assert.Equal(500000m, (await Catalogo(m.Inst, viva)).Base);
    }

    [Fact]
    public async Task Copia_al_catalogo_solo_lo_que_cambia()
    {
        var m = await Mundo();
        var a = await Cat(m.Inst, "BaseMasPluses", 400000m);
        var igual = await Cat(m.Inst, "BaseMasPluses", 450000m);
        var g = await Cat(m.Inst, "Global", 1m, 2m);
        var codA = await CodigoDe(a);
        await Escala(m.Inst, m.U, 2, "Aprobada", "2027-01-01",
            new L(a, "BaseMasPluses", 500000m), new L(igual, "BaseMasPluses", 450000m), new L(g, "Global", 300000m, 1200000m));
        var b = new BitacoraFalsa();
        Assert.Equal(2, await Copiar(m.Inst, new DateOnly(2027, 1, 1), b));
        var ca = await Catalogo(m.Inst, a);
        Assert.Equal(500000m, ca.Base);
        Assert.Equal("Escala 2", ca.Res);
        var cg = await Catalogo(m.Inst, g);
        Assert.Equal((300000m, 1200000m, "Escala 2"), cg);
        Assert.Null((await Catalogo(m.Inst, igual)).Res);
        Assert.Equal(2, b.Filas.Count);
        Assert.All(b.Filas, f => Assert.Equal("categoria_salarial_monto_por_escala", f.Accion));
        var fa = b.Filas.Single(f => f.Json!.Contains(codA));
        Assert.DoesNotContain("500000", fa.Json);
        Assert.Contains("\"numero\":2", fa.Json);
        // Segunda corrida: nada que cambiar, sin bitacora nueva.
        Assert.Equal(0, await Copiar(m.Inst, new DateOnly(2027, 1, 2), b));
        Assert.Equal(2, b.Filas.Count);
    }

    private async Task<string> CodigoDe(long cat)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT codigo_categoria FROM categoria_salarial WHERE id=@i", cn);
        cmd.Parameters.AddWithValue("i", cat);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Escala_futura_no_toca_el_catalogo_hasta_su_fecha()
    {
        var m = await Mundo();
        var a = await Cat(m.Inst, "BaseMasPluses", 400000m);
        var hoy = new DateOnly(2027, 3, 10);
        await Escala(m.Inst, m.U, 1, "Aprobada", hoy.AddDays(1).ToString("yyyy-MM-dd"), new L(a, "BaseMasPluses", 500000m));
        var b = new BitacoraFalsa();
        Assert.Equal(0, await Copiar(m.Inst, hoy, b));
        Assert.Equal(400000m, (await Catalogo(m.Inst, a)).Base);
        Assert.Empty(b.Filas);
        Assert.Equal(1, await Copiar(m.Inst, hoy.AddDays(1), b));
        Assert.Equal(500000m, (await Catalogo(m.Inst, a)).Base);
    }

    [Fact]
    public async Task Hay_alguna_aprobada()
    {
        var m = await Mundo();
        var c = await Cat(m.Inst, "BaseMasPluses", 1m);
        Assert.False(await Leer(m.Inst, s => s.HayAlgunaAsync(m.Inst, default)));
        await Escala(m.Inst, m.U, 1, "Aprobada", "2030-01-01", new L(c, "BaseMasPluses", 1m));
        Assert.True(await Leer(m.Inst, s => s.HayAlgunaAsync(m.Inst, default)));
    }
}
