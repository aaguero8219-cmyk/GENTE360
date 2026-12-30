using Gente360.Dominio.Expediente;
using Gente360.Pruebas.Integracion;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>Inc 35: reglas de BD de la clase de rebajo, las rebajas de la persona, los lotes y las corridas.</summary>
public class MotorEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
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

    private async Task<PostgresException> Falla(string sql, params (string, object?)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
    }

    private sealed record Mundo(long Inst, long U1, long U2, long Persona, long Concepto);

    private async Task<long> CrearPersona(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = Cod("P"), Nombre = "Nombre", PrimerApellido = "Prueba",
            Estado = EstadoPersona.Activo, FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<long> Concepto(long inst, long u, string naturaleza = "Rebajo", string? clase = "Embargo") =>
        (long)(await Admin(@"INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, clase_rebajo, creado_por, creado_en)
            VALUES (@i, @c, 'x', @n, @k, @u, now()) RETURNING id", ("i", inst), ("c", Cod("C")), ("n", naturaleza), ("k", clase), ("u", u)))!;

    private async Task<Mundo> Armar()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(Cod("MOT"));
        var u1 = await d.Usuario(inst, $"a{Guid.NewGuid():N}@e.test", true);
        var u2 = await d.Usuario(inst, $"b{Guid.NewGuid():N}@e.test", true);
        return new Mundo(inst, u1, u2, await CrearPersona(d, inst), 0) with { Concepto = await Concepto(inst, u1) };
    }

    private const string InsertRebajo = @"INSERT INTO planilla.rebajo_persona
        (institucion_id, persona_id, respaldo, vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en, concepto_id, forma, monto, tasa, saldo_inicial,
         beneficiario_nombre, beneficiario_identificacion, referencia, recibido_en)
        VALUES (@i, @p, 'oficio', '2026-01-01', @e, @u, now(), @r, CASE WHEN @r::bigint IS NULL THEN NULL ELSE now() END, @c, @f, @m, @t, @s, 'Beneficiario', '1-1111-1111', 'EXP-1', '2026-01-01')";

    private Task<PostgresException> Rebajo(Mundo m, string forma, decimal? monto, decimal? tasa, decimal? saldo, string estado = "Propuesto", long? resuelto = null, long? concepto = null) =>
        Falla(InsertRebajo, ("i", m.Inst), ("p", m.Persona), ("e", estado), ("u", m.U1), ("r", resuelto), ("c", concepto ?? m.Concepto), ("f", forma), ("m", monto), ("t", tasa), ("s", saldo));

    private async Task RebajoOk(Mundo m, string forma, decimal? monto, decimal? tasa, decimal? saldo) =>
        await Admin(InsertRebajo + " RETURNING id", ("i", m.Inst), ("p", m.Persona), ("e", "Propuesto"), ("u", m.U1), ("r", null), ("c", m.Concepto), ("f", forma), ("m", monto), ("t", tasa), ("s", saldo));

    [Fact]
    public async Task Concepto_rebajo_exige_clase()
    {
        var m = await Armar();
        var ex = await Falla(@"INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, creado_por, creado_en) VALUES (@i, @c, 'x', 'Rebajo', @u, now())",
            ("i", m.Inst), ("c", Cod("C")), ("u", m.U1));
        Assert.Equal("23514", ex.SqlState);
        Assert.Contains("ck_concepto_clase_rebajo", ex.ConstraintName);
        // Y un Pago no lleva clase.
        var ex2 = await Falla(@"INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, clase_rebajo, creado_por, creado_en) VALUES (@i, @c, 'x', 'Pago', 'Embargo', @u, now())",
            ("i", m.Inst), ("c", Cod("C")), ("u", m.U1));
        Assert.Equal("23514", ex2.SqlState);
    }

    [Fact]
    public async Task Clase_no_cambia()
    {
        var m = await Armar();
        var ex = await Falla("UPDATE planilla.concepto SET clase_rebajo = 'Voluntario' WHERE id = @id", ("id", m.Concepto));
        Assert.Equal("23514", ex.SqlState);
    }

    private static decimal? D(string? v) => v is null ? null : decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("MontoFijo", null, null, null)]       // sin monto
    [InlineData("MontoFijo", "100", "0.1", null)]         // monto y tasa
    [InlineData("MontoFijo", "0", null, null)]          // monto cero
    [InlineData("Porcentaje", null, "1.5", null)]       // tasa mayor que 1
    [InlineData("Porcentaje", null, "0", null)]         // tasa cero
    [InlineData("Porcentaje", "100", "0.1", null)]        // monto y tasa
    [InlineData("ParteEmbargable", null, null, null)] // sin saldo
    [InlineData("ParteEmbargable", "100", null, "500")]   // con monto
    [InlineData("ParteEmbargable", null, "0.1", "500")]   // con tasa
    [InlineData("Otra", "100", null, null)]             // forma desconocida
    public async Task Rebajo_exige_forma_coherente(string forma, string? monto, string? tasa, string? saldo)
    {
        var m = await Armar();
        var ex = await Rebajo(m, forma, D(monto), D(tasa), D(saldo));
        Assert.Equal("23514", ex.SqlState);
    }

    [Fact]
    public async Task Rebajo_con_forma_coherente_se_guarda()
    {
        var m = await Armar();
        await RebajoOk(m, "MontoFijo", 100m, null, null);
        await RebajoOk(m, "MontoFijo", 100m, null, 1000m);
        await RebajoOk(m, "Porcentaje", null, 0.25m, null);
        await RebajoOk(m, "ParteEmbargable", null, null, 5000m);
    }

    [Fact]
    public async Task Rebajo_resuelto_por_otra_persona()
    {
        var m = await Armar();
        var ex = await Rebajo(m, "MontoFijo", 100, null, null, "Aprobado", resuelto: m.U1);
        Assert.Equal("23514", ex.SqlState);
        Assert.Contains("ck_rebajo_persona_dos_personas", ex.ConstraintName);
        await Admin(InsertRebajo, ("i", m.Inst), ("p", m.Persona), ("e", "Aprobado"), ("u", m.U1), ("r", m.U2), ("c", m.Concepto), ("f", "MontoFijo"), ("m", 100m), ("t", null), ("s", null));
    }

    [Fact]
    public async Task Rebajo_concepto_de_otra_institucion_o_no_rebajo()
    {
        var m = await Armar();
        var o = await Armar();
        var ex = await Rebajo(m, "MontoFijo", 100, null, null, concepto: o.Concepto);
        Assert.Equal("23503", ex.SqlState);
        var pago = await Concepto(m.Inst, m.U1, "Pago", null);
        var ex2 = await Rebajo(m, "MontoFijo", 100, null, null, concepto: pago);
        Assert.Equal("23503", ex2.SqlState);
    }

    private async Task<long> Lote(long inst, long u, string huella, string estado = "Cargado", long? resuelto = null) =>
        (long)(await Admin(@"INSERT INTO planilla.lote_rebajos (institucion_id, nombre_archivo, huella, filas_leidas, filas_validas, filas_error, estado, cargado_por, cargado_en, resuelto_por, resuelto_en, motivo_rechazo)
            VALUES (@i, 'a.xlsx', @h, 2, 2, 0, @e, @u, now(), @r, CASE WHEN @r::bigint IS NULL THEN NULL ELSE now() END, CASE WHEN @e = 'Rechazado' THEN 'no' END) RETURNING id",
            ("i", inst), ("h", huella), ("e", estado), ("u", u), ("r", resuelto)))!;

    private static string Huella() => (Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Un_solo_lote_por_huella()
    {
        var m = await Armar();
        var h = Huella();
        await Lote(m.Inst, m.U1, h);
        var ex = await Falla(@"INSERT INTO planilla.lote_rebajos (institucion_id, nombre_archivo, huella, filas_leidas, filas_validas, filas_error, estado, cargado_por, cargado_en)
            VALUES (@i, 'b.xlsx', @h, 1, 1, 0, 'Cargado', @u, now())", ("i", m.Inst), ("h", h), ("u", m.U1));
        Assert.Equal("23505", ex.SqlState);
        Assert.Contains("ux_lote_rebajos_huella", ex.ConstraintName);
    }

    [Fact]
    public async Task Huella_de_lote_rechazado_se_puede_volver_a_cargar()
    {
        var m = await Armar();
        var h = Huella();
        await Lote(m.Inst, m.U1, h, "Rechazado", m.U2);
        await Lote(m.Inst, m.U1, h);
    }

    private async Task<long> Periodo(long inst, int anio) =>
        (long)(await Admin(@"INSERT INTO planilla.periodo_pago (institucion_id, anio, numero, frecuencia, desde, hasta, corte_novedades, fecha_pago, estado, creado_por, creado_en)
            VALUES (@i, @a, 1, 'Mensual', make_date(@a, 1, 1), make_date(@a, 1, 31), make_date(@a, 1, 20), make_date(@a, 1, 30), 'Abierto', 1, now()) RETURNING id", ("i", inst), ("a", anio)))!;

    private async Task<long> Corrida(long inst, long periodo, long u, string estado) =>
        (long)(await Admin(@"INSERT INTO planilla.corrida (institucion_id, periodo_id, estado, total, listas, version_motor, solicitada_por, solicitada_en, anulada_por, anulada_en)
            VALUES (@i, @p, @e, 0, 0, 'v1', @u, now(), CASE WHEN @e = 'Anulada' THEN @u END, CASE WHEN @e = 'Anulada' THEN now() END) RETURNING id",
            ("i", inst), ("p", periodo), ("e", estado), ("u", u)))!;

    [Fact]
    public async Task Una_corrida_en_curso_por_periodo()
    {
        var m = await Armar();
        var per = await Periodo(m.Inst, 2300 + Random.Shared.Next(1, 600));
        await Corrida(m.Inst, per, m.U1, "EnProceso");
        var ex = await Falla(@"INSERT INTO planilla.corrida (institucion_id, periodo_id, estado, total, listas, version_motor, solicitada_por, solicitada_en)
            VALUES (@i, @p, 'Pendiente', 0, 0, 'v1', @u, now())", ("i", m.Inst), ("p", per), ("u", m.U1));
        Assert.Equal("23505", ex.SqlState);
        Assert.Contains("ux_corrida_en_curso_periodo", ex.ConstraintName);
    }

    [Fact]
    public async Task Una_corrida_terminada_por_periodo_y_el_recalculo_convive_con_ella()
    {
        var m = await Armar();
        var per = await Periodo(m.Inst, 2300 + Random.Shared.Next(1, 600));
        await Corrida(m.Inst, per, m.U1, "Terminada");
        // Recalculo: la nueva en curso convive con la terminada hasta que termina (Task 7).
        await Corrida(m.Inst, per, m.U1, "Pendiente");
        var ex = await Falla(@"INSERT INTO planilla.corrida (institucion_id, periodo_id, estado, total, listas, version_motor, solicitada_por, solicitada_en)
            VALUES (@i, @p, 'Terminada', 0, 0, 'v1', @u, now())", ("i", m.Inst), ("p", per), ("u", m.U1));
        Assert.Equal("23505", ex.SqlState);
        Assert.Contains("ux_corrida_terminada_periodo", ex.ConstraintName);
    }

    [Fact]
    public async Task Corrida_fallida_exige_codigo_y_no_bloquea_otra()
    {
        var m = await Armar();
        var per = await Periodo(m.Inst, 2300 + Random.Shared.Next(1, 600));
        var ex = await Falla(@"INSERT INTO planilla.corrida (institucion_id, periodo_id, estado, total, listas, version_motor, solicitada_por, solicitada_en)
            VALUES (@i, @p, 'Fallida', 0, 0, 'v1', @u, now())", ("i", m.Inst), ("p", per), ("u", m.U1));
        Assert.Equal("23514", ex.SqlState);
        Assert.Contains("ck_corrida_fallida_codigo", ex.ConstraintName);
        await Admin(@"INSERT INTO planilla.corrida (institucion_id, periodo_id, estado, total, listas, version_motor, solicitada_por, solicitada_en, intentos, codigo_error)
            VALUES (@i, @p, 'Fallida', 0, 0, 'v1', @u, now(), 3, 'fallo_armado') RETURNING id", ("i", m.Inst), ("p", per), ("u", m.U1));
        await Corrida(m.Inst, per, m.U1, "Pendiente");
        var neg = await Falla(@"UPDATE planilla.corrida SET intentos = -1 WHERE institucion_id = @i AND periodo_id = @p AND estado = 'Pendiente'",
            ("i", m.Inst), ("p", per));
        Assert.Equal("23514", neg.SqlState);
    }

    [Fact]
    public async Task Corrida_anulada_o_sustituida_no_bloquea_otra()
    {
        var m = await Armar();
        var per = await Periodo(m.Inst, 2300 + Random.Shared.Next(1, 600));
        await Corrida(m.Inst, per, m.U1, "Anulada");
        await Corrida(m.Inst, per, m.U1, "Sustituida");
        await Corrida(m.Inst, per, m.U1, "Pendiente");
    }

    [Fact]
    public async Task Resultado_unico_por_corrida_y_persona()
    {
        var m = await Armar();
        var per = await Periodo(m.Inst, 2300 + Random.Shared.Next(1, 600));
        var c = await Corrida(m.Inst, per, m.U1, "Pendiente");
        const string ins = @"INSERT INTO planilla.resultado_persona (institucion_id, corrida_id, persona_id, nombramiento_ids, insumos, huella, bruto, cargas_persona, renta, otras_rebajas, neto, cargas_patronales, con_error, requiere_revision)
            VALUES (@i, @c, @p, '1', '{}', 'h', 0, 0, 0, 0, 0, 0, false, false)";
        await Admin(ins + " RETURNING id", ("i", m.Inst), ("c", c), ("p", m.Persona));
        var ex = await Falla(ins, ("i", m.Inst), ("c", c), ("p", m.Persona));
        Assert.Equal("23505", ex.SqlState);
    }

    [Fact]
    public async Task App_no_puede_borrar_en_las_tablas_nuevas()
    {
        var m = await Armar();
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @i, false)", cn))
        {
            set.Parameters.AddWithValue("i", m.Inst.ToString());
            await set.ExecuteScalarAsync();
        }
        foreach (var t in new[] { "rebajo_persona", "lote_rebajos", "lote_rebajos_error", "corrida", "resultado_persona", "resultado_linea", "resultado_alerta" })
        {
            await using var cmd = new NpgsqlCommand($"DELETE FROM planilla.{t}", cn);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal("42501", ex.SqlState);
        }
    }
}
