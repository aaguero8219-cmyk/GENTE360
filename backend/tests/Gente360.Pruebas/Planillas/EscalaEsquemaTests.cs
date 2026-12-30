using Gente360.Pruebas.Integracion;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>Inc 32: reglas de BD de la escala salarial (RLS, sin DELETE, unicidad, doble control, inmutabilidad, aumentos).</summary>
public class EscalaEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Cod(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private async Task<object?> Admin(string sql, params (string, object?)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return await cmd.ExecuteScalarAsync();
    }

    private async Task<(long Inst, long U1, long U2, long U3)> Mundo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(Cod("ESC"));
        var u1 = await d.Usuario(inst, $"a{Guid.NewGuid():N}@e.test", true);
        var u2 = await d.Usuario(inst, $"b{Guid.NewGuid():N}@e.test", true);
        var u3 = await d.Usuario(inst, $"c{Guid.NewGuid():N}@e.test", true);
        return (inst, u1, u2, u3);
    }

    private async Task<long> Escala(long inst, int numero, string estado, long creada, long? enviada = null, string? fecha = null, long? resuelta = null)
    {
        return (long)(await Admin(@"INSERT INTO planilla.escala_salarial
            (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, creada_por, creada_en, enviada_por, enviada_en, resuelta_por, resuelta_en)
            VALUES (@i, @n, @e, @f::date, false, @c, now(), @v, CASE WHEN @v::bigint IS NULL THEN NULL ELSE now() END, @r, CASE WHEN @r::bigint IS NULL THEN NULL ELSE now() END) RETURNING id",
            ("i", inst), ("n", numero), ("e", estado), ("f", fecha), ("c", creada), ("v", enviada), ("r", resuelta)))!;
    }

    private async Task<long> Categoria(long inst) =>
        (long)(await Admin(@"INSERT INTO categoria_salarial (institucion_id, codigo_categoria, tipo, vigente_desde, activo, profesional)
            VALUES (@i, @c, 'BaseMasPluses', '2020-01-01', true, false) RETURNING id", ("i", inst), ("c", Cod("CAT"))))!;

    private async Task<PostgresException> Falla(string sql, params (string, object?)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
    }

    private async Task<NpgsqlConnection> App(long inst)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn);
        cmd.Parameters.AddWithValue("i", inst.ToString());
        await cmd.ExecuteScalarAsync();
        return cn;
    }

    [Fact]
    public async Task Rls_aisla_escalas_entre_instituciones()
    {
        var a = await Mundo();
        var b = await Mundo();
        var idB = await Escala(b.Inst, 1, "Borrador", b.U1);
        await using var cn = await App(a.Inst);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM planilla.escala_salarial WHERE id = @id", cn);
        cmd.Parameters.AddWithValue("id", idB);
        Assert.Equal(0L, await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task App_no_puede_borrar_escalas_ni_lineas()
    {
        var m = await Mundo();
        var e = await Escala(m.Inst, 1, "Borrador", m.U1);
        var cat = await Categoria(m.Inst);
        await Admin("INSERT INTO planilla.escala_salarial_linea (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, ajustada_a_mano) VALUES (@i,@e,@c,false,'BaseMasPluses',false)",
            ("i", m.Inst), ("e", e), ("c", cat));
        await using var cn = await App(m.Inst);
        foreach (var t in new[] { "planilla.escala_salarial_linea", "planilla.escala_salarial" })
        {
            await using var cmd = new NpgsqlCommand($"DELETE FROM {t}", cn);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("42501", ex.SqlState);
        }
    }

    [Fact]
    public async Task Solo_una_escala_abierta_por_institucion()
    {
        var m = await Mundo();
        await Escala(m.Inst, 1, "Borrador", m.U1);
        var ex = await Falla(@"INSERT INTO planilla.escala_salarial (institucion_id, numero, estado, aplica_salario_global, creada_por, creada_en)
            VALUES (@i, 2, 'Borrador', false, @c, now())", ("i", m.Inst), ("c", m.U1));
        Assert.Equal("23505", ex.SqlState);
        Assert.Contains("ux_escala_salarial_abierta", ex.ConstraintName);
    }

    [Fact]
    public async Task Dos_aprobadas_con_la_misma_fecha_fallan()
    {
        var m = await Mundo();
        await Escala(m.Inst, 1, "Aprobada", m.U1, m.U2, "2026-01-01", m.U3);
        var ex = await Falla(@"INSERT INTO planilla.escala_salarial (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, creada_por, creada_en, enviada_por, enviada_en, resuelta_por, resuelta_en)
            VALUES (@i, 2, 'Aprobada', '2026-01-01', false, @c, now(), @v, now(), @r, now())", ("i", m.Inst), ("c", m.U1), ("v", m.U2), ("r", m.U3));
        Assert.Equal("23505", ex.SqlState);
        Assert.Contains("ux_escala_salarial_aprobada_fecha", ex.ConstraintName);
    }

    [Fact]
    public async Task Quien_creo_o_envio_no_puede_resolver()
    {
        var m = await Mundo();
        var e = await Escala(m.Inst, 1, "PorAprobar", m.U1, m.U2, "2026-01-01");
        var ex1 = await Falla("UPDATE planilla.escala_salarial SET estado = 'Aprobada', resuelta_por = @u, resuelta_en = now() WHERE id = @id", ("u", m.U1), ("id", e));
        Assert.Equal("23514", ex1.SqlState);
        var ex2 = await Falla("UPDATE planilla.escala_salarial SET estado = 'Aprobada', resuelta_por = @u, resuelta_en = now() WHERE id = @id", ("u", m.U2), ("id", e));
        Assert.Equal("23514", ex2.SqlState);
        Assert.Equal(1, await Admin("SELECT 1 FROM planilla.escala_salarial WHERE id = @id AND estado = 'PorAprobar'", ("id", e)) is null ? 0 : 1);
    }

    [Fact]
    public async Task Escala_enviada_es_inmutable()
    {
        var m = await Mundo();
        var e = await Escala(m.Inst, 1, "PorAprobar", m.U1, m.U2, "2026-01-01");
        var cat = await Categoria(m.Inst);

        var ex1 = await Falla("UPDATE planilla.escala_salarial SET fecha_aplicacion = '2026-02-01' WHERE id = @id", ("id", e));
        Assert.Equal("23514", ex1.SqlState);
        var ex2 = await Falla("INSERT INTO planilla.escala_salarial_linea (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, ajustada_a_mano) VALUES (@i,@e,@c,false,'BaseMasPluses',false)",
            ("i", m.Inst), ("e", e), ("c", cat));
        Assert.Equal("23514", ex2.SqlState);

        // Aprobar (otra persona) solo cambia estado y resuelta_*.
        await Admin("UPDATE planilla.escala_salarial SET estado = 'Aprobada', resuelta_por = @u, resuelta_en = now() WHERE id = @id", ("u", m.U3), ("id", e));
        foreach (var sql in new[]
        {
            "UPDATE planilla.escala_salarial SET observacion = 'x' WHERE id = @id",
            "UPDATE planilla.escala_salarial SET estado = 'Anulada' WHERE id = @id",
        })
            Assert.Equal("23514", (await Falla(sql, ("id", e))).SqlState);
    }

    [Theory]
    [InlineData("Rechazada")]
    [InlineData("Anulada")]
    public async Task Rechazada_y_anulada_no_admiten_cambios(string estado)
    {
        var m = await Mundo();
        var e = await Escala(m.Inst, 1, "PorAprobar", m.U1, m.U2, "2026-01-01");
        if (estado == "Rechazada")
            await Admin("UPDATE planilla.escala_salarial SET estado = 'Rechazada', resuelta_por = @u, resuelta_en = now(), motivo_rechazo = 'no' WHERE id = @id", ("u", m.U3), ("id", e));
        else
            await Admin("UPDATE planilla.escala_salarial SET estado = 'Anulada', anulada_por = @u, anulada_en = now() WHERE id = @id", ("u", m.U3), ("id", e));
        Assert.Equal("23514", (await Falla("UPDATE planilla.escala_salarial SET observacion = 'x' WHERE id = @id", ("id", e))).SqlState);
    }

    [Fact]
    public async Task Borrador_admite_cambios_y_sus_lineas()
    {
        var m = await Mundo();
        var e = await Escala(m.Inst, 1, "Borrador", m.U1);
        var cat = await Categoria(m.Inst);
        await Admin("UPDATE planilla.escala_salarial SET observacion = 'ok' WHERE id = @id", ("id", e));
        await Admin("INSERT INTO planilla.escala_salarial_linea (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, ajustada_a_mano) VALUES (@i,@e,@c,false,'BaseMasPluses',false)",
            ("i", m.Inst), ("e", e), ("c", cat));
        await Admin("UPDATE planilla.escala_salarial_linea SET monto_base = 100 WHERE escala_id = @e", ("e", e));
    }

    [Fact]
    public async Task Aumentos_negativos_fallan_y_enviar_exige_fecha()
    {
        var m = await Mundo();
        var e = await Escala(m.Inst, 1, "Borrador", m.U1);
        var ex = await Falla("UPDATE planilla.escala_salarial SET valor_aumento_profesional = -1 WHERE id = @id", ("id", e));
        Assert.Equal("23514", ex.SqlState);
        var ex2 = await Falla("UPDATE planilla.escala_salarial SET estado = 'PorAprobar', enviada_por = @u, enviada_en = now() WHERE id = @id", ("u", m.U2), ("id", e));
        Assert.Equal("23514", ex2.SqlState);
    }

    private async Task<long> Linea(long inst, long escala, long cat) =>
        (long)(await Admin("INSERT INTO planilla.escala_salarial_linea (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, ajustada_a_mano) VALUES (@i,@e,@c,false,'BaseMasPluses',false) RETURNING id",
            ("i", inst), ("e", escala), ("c", cat)))!;

    [Fact]
    public async Task Lineas_de_escala_enviada_o_aprobada_no_se_escriben_ni_se_mueven()
    {
        var m = await Mundo();
        var cat = await Categoria(m.Inst);
        var e = await Escala(m.Inst, 1, "Borrador", m.U1);
        var linea = await Linea(m.Inst, e, cat);
        await Admin("UPDATE planilla.escala_salarial SET fecha_aplicacion = '2026-01-01', estado = 'PorAprobar', enviada_por = @u, enviada_en = now() WHERE id = @id", ("u", m.U2), ("id", e));
        Assert.Equal("23514", (await Falla("UPDATE planilla.escala_salarial_linea SET monto_base = 5 WHERE id = @id", ("id", linea))).SqlState);

        await Admin("UPDATE planilla.escala_salarial SET estado = 'Aprobada', resuelta_por = @u, resuelta_en = now() WHERE id = @id", ("u", m.U3), ("id", e));
        Assert.Equal("23514", (await Falla("UPDATE planilla.escala_salarial_linea SET monto_base = 5 WHERE id = @id", ("id", linea))).SqlState);
        var cat2 = await Categoria(m.Inst);
        Assert.Equal("23514", (await Falla("INSERT INTO planilla.escala_salarial_linea (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, ajustada_a_mano) VALUES (@i,@e,@c,false,'BaseMasPluses',false)",
            ("i", m.Inst), ("e", e), ("c", cat2))).SqlState);

        // Mover la linea a una escala en borrador tampoco vale.
        var borrador = await Escala(m.Inst, 2, "Borrador", m.U1);
        Assert.Equal("23514", (await Falla("UPDATE planilla.escala_salarial_linea SET escala_id = @b WHERE id = @id", ("b", borrador), ("id", linea))).SqlState);
    }

    [Fact]
    public async Task Doble_control_exige_quien_envio_resolvio_y_anulo()
    {
        var m = await Mundo();
        var e = await Escala(m.Inst, 1, "Borrador", m.U1);
        await Admin("UPDATE planilla.escala_salarial SET fecha_aplicacion = '2026-01-01' WHERE id = @id", ("id", e));
        // A PorAprobar sin quien envio.
        Assert.Equal("23514", (await Falla("UPDATE planilla.escala_salarial SET estado = 'PorAprobar' WHERE id = @id", ("id", e))).SqlState);
        await Admin("UPDATE planilla.escala_salarial SET estado = 'PorAprobar', enviada_por = @u, enviada_en = now() WHERE id = @id", ("u", m.U2), ("id", e));
        // Aprobar o rechazar sin quien resuelve; anular sin quien anula.
        Assert.Equal("23514", (await Falla("UPDATE planilla.escala_salarial SET estado = 'Aprobada' WHERE id = @id", ("id", e))).SqlState);
        Assert.Equal("23514", (await Falla("UPDATE planilla.escala_salarial SET estado = 'Rechazada' WHERE id = @id", ("id", e))).SqlState);
        Assert.Equal("23514", (await Falla("UPDATE planilla.escala_salarial SET estado = 'Anulada' WHERE id = @id", ("id", e))).SqlState);
    }
}
