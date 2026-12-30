using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Infraestructura.Planillas.Escala;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>Inc 32: armado de escalas (aumento profesional/no profesional, escala inicial del catalogo, recalculo en borrador).</summary>
public class ArmadoEscalaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed class RelojFijo(DateOnly hoy) : IReloj { public DateOnly HoyCR() => hoy; }

    private static string Cod(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    [Fact]
    public void Porcentaje_redondea_a_dos_decimales()
    {
        Assert.Equal(341666.66m, ArmadorEscalaSalarial.AplicarAumento(333333.33m, TipoAumento.Porcentaje, 2.5m));
        Assert.Equal(1000.51m, ArmadorEscalaSalarial.AplicarAumento(1000.01m, TipoAumento.Porcentaje, 0.05m));
        Assert.Equal(10.01m, ArmadorEscalaSalarial.AplicarAumento(10.00m, TipoAumento.Porcentaje, 0.05m));
    }

    [Fact]
    public void Monto_suma_fijo()
    {
        Assert.Equal(515000m, ArmadorEscalaSalarial.AplicarAumento(500000m, TipoAumento.Monto, 15000m));
        Assert.Equal(500000m, ArmadorEscalaSalarial.AplicarAumento(500000m, null, null));
    }

    private async Task<(long Inst, long U)> Mundo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(Cod("ARM"));
        var u = await d.Usuario(inst, $"a{Guid.NewGuid():N}@e.test", true);
        return (inst, u);
    }

    private async Task<object?> Admin(string sql, params (string, object?)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return await cmd.ExecuteScalarAsync();
    }

    private Task<long> Cat(long inst, string tipo, bool prof, decimal? basem, decimal? global = null, string? hasta = null, bool activo = true) =>
        Admin(@"INSERT INTO categoria_salarial (institucion_id, codigo_categoria, tipo, salario_base, monto_global, vigente_desde, vigente_hasta, activo, profesional)
            VALUES (@i, @c, @t, @b, @g, '2020-01-01', @h::date, @a, @p) RETURNING id",
            ("i", inst), ("c", Cod("CAT")), ("t", tipo), ("b", basem), ("g", global), ("h", hasta), ("a", activo), ("p", prof)).ContinueWith(t => (long)t.Result!);

    /// <summary>Inserta una escala Aprobada con sus lineas (se desactivan los triggers de inmutabilidad solo en esta sesion).</summary>
    private async Task<long> AprobadaConLineas(long inst, long creada, string fecha, params (long Cat, bool Prof, decimal Monto)[] lineas)
    {
        var d = new DatosTenant(pg);
        var u2 = await d.Usuario(inst, $"b{Guid.NewGuid():N}@e.test", true);
        var u3 = await d.Usuario(inst, $"c{Guid.NewGuid():N}@e.test", true);
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
        await using var c1 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial
            (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, creada_por, creada_en, enviada_por, enviada_en, resuelta_por, resuelta_en)
            VALUES (@i, 1, 'Aprobada', @f::date, false, @c, now(), @v, now(), @r, now()) RETURNING id", cn);
        c1.Parameters.AddWithValue("i", inst); c1.Parameters.AddWithValue("f", fecha); c1.Parameters.AddWithValue("c", creada);
        c1.Parameters.AddWithValue("v", u2); c1.Parameters.AddWithValue("r", u3);
        var id = (long)(await c1.ExecuteScalarAsync())!;
        foreach (var l in lineas)
        {
            await using var c2 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial_linea
                (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, monto_base, ajustada_a_mano) VALUES (@i,@e,@c,@p,'BaseMasPluses',@m,false)", cn);
            c2.Parameters.AddWithValue("i", inst); c2.Parameters.AddWithValue("e", id); c2.Parameters.AddWithValue("c", l.Cat);
            c2.Parameters.AddWithValue("p", l.Prof); c2.Parameters.AddWithValue("m", l.Monto);
            await c2.ExecuteNonQueryAsync();
        }
        return id;
    }

    private async Task<T> Armador<T>(long inst, Func<ArmadorEscalaSalarial, Gente360.Infraestructura.Persistencia.PlanillasDbContext, Task<T>> f)
    {
        var ctx = new ContextoPrueba { InstitucionId = inst };
        await using var g = pg.CrearContextoApp(ctx);
        await using var p = pg.CrearPlanillasApp(ctx);
        return await f(new ArmadorEscalaSalarial(g, p, new RelojFijo(new DateOnly(2027, 1, 15))), p);
    }

    private async Task<List<EscalaSalarialLinea>> Lineas(long inst, long escala)
    {
        await using var p = pg.CrearPlanillasApp(new ContextoPrueba { InstitucionId = inst });
        return await p.LineasEscalaSalarial.AsNoTracking().Where(x => x.EscalaId == escala).ToListAsync();
    }

    private static ArmadoEscala Datos(string? fecha = "2027-02-01", bool global = false, TipoAumento? tp = null, decimal? vp = null, TipoAumento? tn = null, decimal? vn = null) =>
        new(fecha is null ? null : DateOnly.Parse(fecha), global, tp, vp, tn, vn, null, null);

    [Fact]
    public async Task Escala_inicial_copia_montos_del_catalogo()
    {
        var m = await Mundo();
        var a = await Cat(m.Inst, "BaseMasPluses", false, 400000m);
        var b = await Cat(m.Inst, "BaseMasPluses", true, 900000m);
        var g = await Cat(m.Inst, "Global", false, 300000m, 1200000m);
        var e = await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos(), m.U, default));
        Assert.Equal(1, e.Numero);
        Assert.Equal(EstadoEscala.Borrador, e.Estado);
        Assert.Null(e.EscalaBaseId);
        var ls = await Lineas(m.Inst, e.Id);
        Assert.Equal(3, ls.Count);
        Assert.Equal(400000m, ls.Single(l => l.CategoriaSalarialId == a).MontoBase);
        Assert.Equal(900000m, ls.Single(l => l.CategoriaSalarialId == b).MontoBaseAnterior);
        var lg = ls.Single(l => l.CategoriaSalarialId == g);
        Assert.Equal(1200000m, lg.MontoGlobal);
        Assert.Equal(1200000m, lg.MontoGlobalAnterior);
        Assert.All(ls.Where(l => l.CategoriaSalarialId != g), l => Assert.Null(l.MontoGlobal));
    }

    [Fact]
    public async Task Escala_con_aumento_distingue_profesional()
    {
        var m = await Mundo();
        var p = await Cat(m.Inst, "BaseMasPluses", true, 1m);
        var n = await Cat(m.Inst, "BaseMasPluses", false, 1m);
        var e1 = await AprobadaConLineas(m.Inst, m.U, "2026-01-01", (p, true, 1000000m), (n, false, 500000m));
        var e = await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos(tp: TipoAumento.Porcentaje, vp: 2m, tn: TipoAumento.Monto, vn: 10000m), m.U, default));
        Assert.Equal(2, e.Numero);
        Assert.Equal(e1, e.EscalaBaseId);
        var ls = await Lineas(m.Inst, e.Id);
        var lp = ls.Single(l => l.CategoriaSalarialId == p);
        var ln = ls.Single(l => l.CategoriaSalarialId == n);
        Assert.Equal(1020000m, lp.MontoBase);
        Assert.Equal(510000m, ln.MontoBase);
        Assert.Equal(1000000m, lp.MontoBaseAnterior);
        Assert.Equal(500000m, ln.MontoBaseAnterior);
    }

    [Fact]
    public async Task Categoria_vencida_antes_de_la_fecha_no_entra()
    {
        var m = await Mundo();
        var ok = await Cat(m.Inst, "BaseMasPluses", false, 100m, hasta: "2027-02-01");
        await Cat(m.Inst, "BaseMasPluses", false, 100m, hasta: "2027-01-31");
        await Cat(m.Inst, "BaseMasPluses", false, 100m, activo: false);
        var e = await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos(), m.U, default));
        var ls = await Lineas(m.Inst, e.Id);
        Assert.Equal(ok, Assert.Single(ls).CategoriaSalarialId);
    }

    [Fact]
    public async Task No_se_arma_con_otra_abierta()
    {
        var m = await Mundo();
        await Cat(m.Inst, "BaseMasPluses", false, 100m);
        await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos(), m.U, default));
        var ex = await Assert.ThrowsAsync<ReglaEscalaException>(() => Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos(), m.U, default)));
        Assert.Equal("escala_abierta", ex.Codigo);
    }

    [Fact]
    public async Task Global_con_aumento_cero_se_rechaza()
    {
        var m = await Mundo();
        var c = await Cat(m.Inst, "BaseMasPluses", true, 1m);
        await AprobadaConLineas(m.Inst, m.U, "2026-01-01", (c, true, 100m));
        var ex = await Assert.ThrowsAsync<ReglaEscalaException>(() => Armador(m.Inst,
            (s, _) => s.ArmarAsync(m.Inst, Datos(global: true, tp: TipoAumento.Porcentaje, vp: 0m, tn: TipoAumento.Porcentaje, vn: 3m), m.U, default)));
        Assert.Equal("aumento_cero_con_global", ex.Codigo);
    }

    [Fact]
    public async Task Cambiar_fecha_recalcula_sin_pisar_ajustes()
    {
        var m = await Mundo();
        var a = await Cat(m.Inst, "BaseMasPluses", false, 1m);
        var b = await Cat(m.Inst, "BaseMasPluses", false, 1m);
        var e1 = await AprobadaConLineas(m.Inst, m.U, "2026-01-01", (a, false, 100000m), (b, false, 200000m));
        var e = await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos(tn: TipoAumento.Porcentaje, vn: 10m), m.U, default));
        await Admin("UPDATE planilla.escala_salarial_linea SET monto_base = 123456, ajustada_a_mano = true WHERE escala_id = @e AND categoria_salarial_id = @c", ("e", e.Id), ("c", a));
        await Armador(m.Inst, (s, _) => s.ActualizarEncabezadoAsync(e, Datos("2027-03-01", tn: TipoAumento.Porcentaje, vn: 20m), default).ContinueWith(_ => 0));
        var ls = await Lineas(m.Inst, e.Id);
        Assert.Equal(123456m, ls.Single(l => l.CategoriaSalarialId == a).MontoBase);
        Assert.Equal(240000m, ls.Single(l => l.CategoriaSalarialId == b).MontoBase);
        Assert.Equal(e1, e.EscalaBaseId);
    }

    [Fact]
    public async Task Categoria_que_deja_de_entrar_se_retira_y_al_volver_se_reactiva_la_misma_fila()
    {
        var m = await Mundo();
        var a = await Cat(m.Inst, "BaseMasPluses", false, 1m);
        var b = await Cat(m.Inst, "BaseMasPluses", false, 1m, hasta: "2027-02-15");
        await AprobadaConLineas(m.Inst, m.U, "2026-01-01", (a, false, 100000m), (b, false, 200000m));
        var e = await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos("2027-02-01", tn: TipoAumento.Porcentaje, vn: 10m), m.U, default));
        var idB = (await Lineas(m.Inst, e.Id)).Single(l => l.CategoriaSalarialId == b).Id;

        // Con la fecha despues del vencimiento, b se retira (la fila queda) y no cuenta como linea activa.
        await Armador(m.Inst, (s, _) => s.ActualizarEncabezadoAsync(e, Datos("2027-03-01", tn: TipoAumento.Porcentaje, vn: 10m), default).ContinueWith(_ => 0));
        var ls = await Lineas(m.Inst, e.Id);
        Assert.Equal(2, ls.Count);
        Assert.NotNull(ls.Single(l => l.CategoriaSalarialId == b).RetiradaEn);
        Assert.Equal(a, Assert.Single(ls, l => l.RetiradaEn is null).CategoriaSalarialId);

        // Al volver la fecha, se reactiva la misma fila con el monto recalculado (nuevo porcentaje).
        await Armador(m.Inst, (s, _) => s.ActualizarEncabezadoAsync(e, Datos("2027-02-01", tn: TipoAumento.Porcentaje, vn: 20m), default).ContinueWith(_ => 0));
        ls = await Lineas(m.Inst, e.Id);
        Assert.Equal(2, ls.Count);
        var lb = ls.Single(l => l.CategoriaSalarialId == b);
        Assert.Equal(idB, lb.Id);
        Assert.Null(lb.RetiradaEn);
        Assert.Equal(240000m, lb.MontoBase);
    }


    /// <summary>Agrega a una escala aprobada una linea compuesta con monto global (triggers apagados solo en esta sesion).</summary>
    private async Task LineaConGlobal(long inst, long escala, long cat, decimal monto, decimal global)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
        await using var c2 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial_linea
            (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, monto_base, monto_global, ajustada_a_mano) VALUES (@i,@e,@c,false,'BaseMasPluses',@m,@g,false)", cn);
        c2.Parameters.AddWithValue("i", inst); c2.Parameters.AddWithValue("e", escala); c2.Parameters.AddWithValue("c", cat);
        c2.Parameters.AddWithValue("m", monto); c2.Parameters.AddWithValue("g", global);
        await c2.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Monto_global_de_una_categoria_compuesta_recibe_el_aumento()
    {
        var m = await Mundo();
        var c = await Cat(m.Inst, "BaseMasPluses", false, 800000m, 1000000m);
        var sin = await Cat(m.Inst, "BaseMasPluses", false, 500000m);
        var e1 = await AprobadaConLineas(m.Inst, m.U, "2026-01-01");
        await LineaConGlobal(m.Inst, e1, c, 800000m, 1000000m);
        var e = await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos(tp: TipoAumento.Porcentaje, vp: 5m, tn: TipoAumento.Porcentaje, vn: 5m), m.U, default));
        var ls = await Lineas(m.Inst, e.Id);
        var l = ls.Single(x => x.CategoriaSalarialId == c);
        Assert.Equal(800000m, l.MontoBaseAnterior);
        Assert.Equal(1000000m, l.MontoGlobalAnterior);
        Assert.Equal(840000m, l.MontoBase);
        Assert.Equal(1050000m, l.MontoGlobal);
        Assert.Null(ls.Single(x => x.CategoriaSalarialId == sin).MontoGlobal);
    }

    [Fact]
    public async Task Global_anterior_cae_al_catalogo_si_la_escala_base_no_lo_trae()
    {
        var m = await Mundo();
        var c = await Cat(m.Inst, "BaseMasPluses", false, 800000m);
        await AprobadaConLineas(m.Inst, m.U, "2026-01-01", (c, false, 800000m));
        await Admin("UPDATE categoria_salarial SET monto_global = 1000000 WHERE id = @c", ("c", c));
        var e = await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos(tp: TipoAumento.Porcentaje, vp: 5m, tn: TipoAumento.Porcentaje, vn: 5m), m.U, default));
        var l = Assert.Single(await Lineas(m.Inst, e.Id));
        Assert.Equal(1000000m, l.MontoGlobalAnterior);
        Assert.Equal(1050000m, l.MontoGlobal);
    }

    [Fact]
    public async Task Reactivar_una_linea_compuesta_conserva_su_global_anterior()
    {
        var m = await Mundo();
        var a = await Cat(m.Inst, "BaseMasPluses", false, 1m);
        var b = await Cat(m.Inst, "BaseMasPluses", false, 1m, 2000000m, hasta: "2027-02-15");
        var e1 = await AprobadaConLineas(m.Inst, m.U, "2026-01-01", (a, false, 100000m));
        await LineaConGlobal(m.Inst, e1, b, 200000m, 2000000m);
        var e = await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos("2027-02-01", tn: TipoAumento.Porcentaje, vn: 10m), m.U, default));
        await Armador(m.Inst, (s, _) => s.ActualizarEncabezadoAsync(e, Datos("2027-03-01", tn: TipoAumento.Porcentaje, vn: 10m), default).ContinueWith(_ => 0));
        await Armador(m.Inst, (s, _) => s.ActualizarEncabezadoAsync(e, Datos("2027-02-01", tn: TipoAumento.Porcentaje, vn: 20m), default).ContinueWith(_ => 0));
        var lb = (await Lineas(m.Inst, e.Id)).Single(l => l.CategoriaSalarialId == b);
        Assert.Null(lb.RetiradaEn);
        Assert.Equal(2000000m, lb.MontoGlobalAnterior);
        Assert.Equal(2400000m, lb.MontoGlobal);
        Assert.Equal(240000m, lb.MontoBase);
    }
    [Fact]
    public async Task Linea_retirada_de_la_escala_base_no_aporta_monto_anterior()
    {
        var m = await Mundo();
        var a = await Cat(m.Inst, "BaseMasPluses", false, 1m);
        var c = await Cat(m.Inst, "BaseMasPluses", false, 300000m);
        var e1 = await AprobadaConLineas(m.Inst, m.U, "2026-01-01", (a, false, 100000m), (c, false, 999m));
        // La linea de C se retiro cuando la escala base era borrador: nunca se aprobo (triggers apagados solo en esta sesion).
        await using (var cn = new NpgsqlConnection(pg.CadenaAdmin))
        {
            await cn.OpenAsync();
            await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
            await using var c1 = new NpgsqlCommand("UPDATE planilla.escala_salarial_linea SET retirada_en = now() WHERE escala_id = @e AND categoria_salarial_id = @c", cn);
            c1.Parameters.AddWithValue("e", e1); c1.Parameters.AddWithValue("c", c);
            Assert.Equal(1, await c1.ExecuteNonQueryAsync());
        }

        var e = await Armador(m.Inst, (s, _) => s.ArmarAsync(m.Inst, Datos(tn: TipoAumento.Porcentaje, vn: 10m), m.U, default));
        var ls = await Lineas(m.Inst, e.Id);
        var lc = ls.Single(l => l.CategoriaSalarialId == c);
        Assert.Equal(300000m, lc.MontoBaseAnterior);
        Assert.Equal(330000m, lc.MontoBase);
        Assert.Equal(100000m, ls.Single(l => l.CategoriaSalarialId == a).MontoBaseAnterior);
    }
}
