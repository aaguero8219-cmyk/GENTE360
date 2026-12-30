using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Pruebas.Integracion;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 34 T2: esquema de planilla.valor_plus_puesto (EXCLUDE de vigencia, CHECK, trigger de inmutabilidad, RLS, FK compuestas).
/// SQL directo con el rol de la app.
/// </summary>
public class ValorPlusPuestoEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private sealed record Sembrado(long Inst, long Plus, long Columna, long PlusPuesto);

    private async Task<NpgsqlConnection> ConexionApp(long institucion)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn);
        set.Parameters.AddWithValue("v", institucion.ToString());
        await set.ExecuteNonQueryAsync();
        return cn;
    }

    private async Task<long> InsertarPlus(long inst, string codigo)
    {
        await using var cn = await ConexionApp(inst);
        await using var cmd = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, creado_por, creado_en)
              VALUES (@i, @c, 'Plus ' || @c, 'Anios', true, 1, now()) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("c", codigo);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<long> NuevaPlaza(DatosTenant d, long inst, string numero)
    {
        await using var db = d.Admin();
        var p = new Plaza
        {
            InstitucionId = inst, Numero = numero, Clase = "C", Jornada = "TC", Condicion = Condicion.Propiedad,
            Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>Inserta plus, columna y plus_puesto de la institucion y devuelve sus ids.</summary>
    private async Task<Sembrado> Sembrar(DatosTenant d, long inst, string marca)
    {
        var plus = await InsertarPlus(inst, ("VP_" + marca + "_" + Guid.NewGuid().ToString("N")[..6]).ToUpperInvariant());
        var plaza = await NuevaPlaza(d, inst, "P-" + marca + "-" + Guid.NewGuid().ToString("N")[..6]);
        await using var cn = await ConexionApp(inst);
        await using var c1 = new NpgsqlCommand(
            @"INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden)
              VALUES (@i, @p, 'Valor', 'MontoOPorcentaje', 1) RETURNING id", cn);
        c1.Parameters.AddWithValue("i", inst);
        c1.Parameters.AddWithValue("p", plus);
        var columna = (long)(await c1.ExecuteScalarAsync())!;
        await using var c2 = new NpgsqlCommand(
            @"INSERT INTO planilla.plus_puesto (institucion_id, plaza_id, plus_id, asignado_en, observacion_asignacion)
              VALUES (@i, @z, @p, now(), 'Resolucion') RETURNING id", cn);
        c2.Parameters.AddWithValue("i", inst);
        c2.Parameters.AddWithValue("z", plaza);
        c2.Parameters.AddWithValue("p", plus);
        return new Sembrado(inst, plus, columna, (long)(await c2.ExecuteScalarAsync())!);
    }

    private static async Task<long> Valor(NpgsqlConnection cn, Sembrado s, string desde, string? hasta = null,
        string? modo = null, decimal? numero = 1000m, string? texto = null, long? columna = null, long? inst = null, long? asignacion = null)
    {
        var cerrado = hasta is not null;
        await using var cmd = new NpgsqlCommand(
            $@"INSERT INTO planilla.valor_plus_puesto (institucion_id, plus_puesto_id, columna_id, modo, valor_numero, valor_texto,
                  vigente_desde, vigente_hasta, registrado_por, registrado_en, cerrado_por, cerrado_en)
              VALUES (@i, @a, @c, @m, @n, @t, @d::date, @h::date, 1, now(), {(cerrado ? "1" : "NULL")}, {(cerrado ? "now()" : "NULL")})
              RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst ?? s.Inst);
        cmd.Parameters.AddWithValue("a", asignacion ?? s.PlusPuesto);
        cmd.Parameters.AddWithValue("c", columna ?? s.Columna);
        cmd.Parameters.AddWithValue("m", (object?)modo ?? DBNull.Value);
        cmd.Parameters.AddWithValue("n", (object?)numero ?? DBNull.Value);
        cmd.Parameters.AddWithValue("t", (object?)texto ?? DBNull.Value);
        cmd.Parameters.AddWithValue("d", desde);
        cmd.Parameters.AddWithValue("h", (object?)hasta ?? DBNull.Value);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<PostgresException> Falla(Func<Task> accion)
    {
        var ex = await Assert.ThrowsAsync<PostgresException>(accion);
        return ex;
    }

    [Fact]
    public async Task dos_valores_traslapados_los_rechaza_la_bd()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-sol"), "sol");
        await using var cn = await ConexionApp(s.Inst);
        await Valor(cn, s, "2027-01-01", "2027-02-01");
        var ex = await Falla(() => Valor(cn, s, "2027-01-15"));
        Assert.Equal("23P01", ex.SqlState);
        Assert.Equal("ex_valor_plus_puesto_sin_solape", ex.ConstraintName);
        // fin exclusivo: el que empieza justo donde el otro termina entra
        await Valor(cn, s, "2027-02-01");
    }

    [Fact]
    public async Task un_valor_anulado_no_choca_con_otro()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-anu"), "anu");
        await using var cn = await ConexionApp(s.Inst);
        await Valor(cn, s, "2027-03-01", "2027-03-01");
        await Valor(cn, s, "2027-01-01");
    }

    [Fact]
    public async Task exactamente_un_valor_y_modo_coherente()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-uno"), "uno");
        await using var cn = await ConexionApp(s.Inst);
        Assert.Equal("23514", (await Falla(() => Valor(cn, s, "2027-01-01", numero: 5m, texto: "x"))).SqlState);
        Assert.Equal("23514", (await Falla(() => Valor(cn, s, "2027-01-01", numero: null, texto: null))).SqlState);
        Assert.Equal("23514", (await Falla(() => Valor(cn, s, "2027-01-01", modo: "Monto", numero: null, texto: "x"))).SqlState);
        await Valor(cn, s, "2027-01-01", modo: "Monto", numero: 5m);
    }

    [Fact]
    public async Task porcentaje_solo_entre_cero_y_cien()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-por"), "por");
        await using var cn = await ConexionApp(s.Inst);
        Assert.Equal("23514", (await Falla(() => Valor(cn, s, "2027-01-01", modo: "Porcentaje", numero: 0m))).SqlState);
        Assert.Equal("23514", (await Falla(() => Valor(cn, s, "2027-01-01", modo: "Porcentaje", numero: 100.0001m))).SqlState);
        await Valor(cn, s, "2027-01-01", "2027-02-01", modo: "Porcentaje", numero: 100m);
        await Valor(cn, s, "2027-02-01", modo: "Porcentaje", numero: 0.0001m);
    }

    [Fact]
    public async Task vigente_hasta_anterior_al_inicio_se_rechaza()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-vig"), "vig");
        await using var cn = await ConexionApp(s.Inst);
        Assert.Equal("23514", (await Falla(() => Valor(cn, s, "2027-02-01", "2027-01-01"))).SqlState);
    }

    [Fact]
    public async Task una_fila_solo_admite_cerrarse()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-inm"), "inm");
        await using var cn = await ConexionApp(s.Inst);
        var id = await Valor(cn, s, "2027-01-01");

        async Task Actualizar(string set)
        {
            await using var cmd = new NpgsqlCommand($"UPDATE planilla.valor_plus_puesto SET {set} WHERE id = @id", cn);
            cmd.Parameters.AddWithValue("id", id);
            await cmd.ExecuteNonQueryAsync();
        }

        Assert.Equal("23514", (await Falla(() => Actualizar("valor_numero = 2"))).SqlState);
        Assert.Equal("23514", (await Falla(() => Actualizar("vigente_desde = '2027-01-02'"))).SqlState);
        await Actualizar("vigente_hasta = '2027-06-01', cerrado_por = 1, cerrado_en = now()");
        Assert.Equal("23514", (await Falla(() => Actualizar("vigente_hasta = '2027-07-01'"))).SqlState);
    }

    private static DateOnly HoyCR => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
    private static string F(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static async Task Actualizar(NpgsqlConnection cn, long id, string set)
    {
        await using var cmd = new NpgsqlCommand($"UPDATE planilla.valor_plus_puesto SET {set} WHERE id = @id", cn);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task un_cierre_futuro_se_puede_adelantar()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-ade"), "ade");
        await using var cn = await ConexionApp(s.Inst);
        var desde = HoyCR.AddDays(-30);
        var id = await Valor(cn, s, F(desde), F(HoyCR.AddYears(1)));

        // Adelantar, pero nunca dejando el rango invertido ni cambiando otra cosa.
        Assert.Equal("23514", (await Falla(() => Actualizar(cn, id, $"vigente_hasta = '{F(desde.AddDays(-1))}', cerrado_en = now()"))).SqlState);
        Assert.Equal("23514", (await Falla(() => Actualizar(cn, id, $"vigente_hasta = '{F(HoyCR.AddDays(10))}', valor_numero = 2"))).SqlState);
        Assert.Equal("23514", (await Falla(() => Actualizar(cn, id, $"vigente_hasta = '{F(HoyCR.AddDays(10))}', cerrado_por = NULL"))).SqlState);

        await Actualizar(cn, id, $"vigente_hasta = '{F(HoyCR.AddDays(10))}', cerrado_por = 2, cerrado_en = now()");
        // Aun futuro: se puede adelantar otra vez, hasta anularlo (hasta = desde).
        await Actualizar(cn, id, $"vigente_hasta = '{F(desde)}', cerrado_por = 2, cerrado_en = now()");
        await using var lee = new NpgsqlCommand("SELECT vigente_hasta FROM planilla.valor_plus_puesto WHERE id = @id", cn);
        lee.Parameters.AddWithValue("id", id);
        Assert.Equal(desde, (DateOnly)(await lee.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task un_cierre_que_ya_rigio_no_se_puede_tocar()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-pas"), "pas");
        await using var cn = await ConexionApp(s.Inst);
        var desde = HoyCR.AddDays(-60);
        var pasado = await Valor(cn, s, F(desde), F(HoyCR.AddDays(-10)));
        Assert.Equal("23514", (await Falla(() => Actualizar(cn, pasado, $"vigente_hasta = '{F(HoyCR.AddDays(-20))}', cerrado_por = 2, cerrado_en = now()"))).SqlState);
        // El que termina hoy ya no es futuro: tampoco.
        var hoy = await Valor(cn, s, F(HoyCR.AddDays(-10)), F(HoyCR));
        Assert.Equal("23514", (await Falla(() => Actualizar(cn, hoy, $"vigente_hasta = '{F(HoyCR.AddDays(-5))}', cerrado_por = 2, cerrado_en = now()"))).SqlState);
    }

    [Fact]
    public async Task un_cierre_no_se_puede_posponer()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-pos"), "pos");
        await using var cn = await ConexionApp(s.Inst);
        var id = await Valor(cn, s, F(HoyCR.AddDays(-5)), F(HoyCR.AddDays(20)));
        Assert.Equal("23514", (await Falla(() => Actualizar(cn, id, $"vigente_hasta = '{F(HoyCR.AddDays(40))}', cerrado_por = 2, cerrado_en = now()"))).SqlState);
        Assert.Equal("23514", (await Falla(() => Actualizar(cn, id, "vigente_hasta = NULL, cerrado_por = NULL, cerrado_en = NULL"))).SqlState);
        Assert.Equal("23514", (await Falla(() => Actualizar(cn, id, "cerrado_por = 2"))).SqlState);
    }

    [Fact]
    public async Task rls_aisla_lectura_y_rechaza_escritura_cruzada()
    {
        var d = new DatosTenant(pg);
        var a = await Sembrar(d, await d.Institucion("vpp-rlsa"), "rlsa");
        var instB = await d.Institucion("vpp-rlsb");
        await using (var cnA = await ConexionApp(a.Inst)) await Valor(cnA, a, "2027-01-01");

        await using var cnB = await ConexionApp(instB);
        await using var cuenta = new NpgsqlCommand("SELECT count(*) FROM planilla.valor_plus_puesto WHERE institucion_id = @i", cnB);
        cuenta.Parameters.AddWithValue("i", a.Inst);
        Assert.Equal(0L, (long)(await cuenta.ExecuteScalarAsync())!);
        var ex = await Falla(() => Valor(cnB, a, "2027-05-01"));
        Assert.Equal("42501", ex.SqlState);
    }

    [Fact]
    public async Task no_cuelga_de_asignacion_ni_columna_de_otra_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await Sembrar(d, await d.Institucion("vpp-fka"), "fka");
        var b = await Sembrar(d, await d.Institucion("vpp-fkb"), "fkb");
        await using var cn = await ConexionApp(a.Inst);
        Assert.Equal("23503", (await Falla(() => Valor(cn, a, "2027-01-01", asignacion: b.PlusPuesto))).SqlState);
        Assert.Equal("23503", (await Falla(() => Valor(cn, a, "2027-01-01", columna: b.Columna))).SqlState);
    }

    [Fact]
    public async Task la_app_no_puede_borrar()
    {
        var d = new DatosTenant(pg);
        var s = await Sembrar(d, await d.Institucion("vpp-del"), "del");
        await using var cn = await ConexionApp(s.Inst);
        var id = await Valor(cn, s, "2027-01-01");
        await using var cmd = new NpgsqlCommand("DELETE FROM planilla.valor_plus_puesto WHERE id = @id", cn);
        cmd.Parameters.AddWithValue("id", id);
        Assert.Equal("42501", (await Falla(() => cmd.ExecuteNonQueryAsync())).SqlState);
    }
}
