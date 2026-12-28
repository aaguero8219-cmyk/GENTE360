using Gente360.Pruebas.Integracion;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 29, pluses salariales: esquema y RLS. Aislamiento por institucion, codigo con formato y con trigger de identidad,
/// y la columna de estructura solo cuelga de un plus de su propia institucion (FK compuesta). Cada prueba usa
/// instituciones y codigos propios.
/// </summary>
public class PlusesTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Codigo(string prefijo) => (prefijo + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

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
              VALUES (@i, @c, 'Plus de prueba', 'Anios', true, 1, now()) RETURNING id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        cmd.Parameters.AddWithValue("c", codigo);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Rls_aisla_pluses_entre_instituciones()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("plus-rls-a");
        var b = await d.Institucion("plus-rls-b");
        var codigo = Codigo("RLS");
        var id = await InsertarPlus(a, codigo);

        await using (var cn = await ConexionApp(a))
        await using (var cmd = new NpgsqlCommand("SELECT count(*) FROM planilla.plus_salarial WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", id);
            Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync())!);
        }
        await using (var cn = await ConexionApp(b))
        await using (var cmd = new NpgsqlCommand("SELECT count(*) FROM planilla.plus_salarial WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("id", id);
            Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
        }
    }

    [Fact]
    public async Task Codigo_invalido_lo_rechaza_la_bd()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plus-cod");
        var ex = await Assert.ThrowsAsync<PostgresException>(() => InsertarPlus(inst, "minuscula"));
        Assert.Equal("23514", ex.SqlState);
    }

    [Fact]
    public async Task Codigo_es_inmutable_tras_el_alta()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion("plus-inm");
        var id = await InsertarPlus(inst, Codigo("INM"));

        await using var cn = await ConexionApp(inst);
        await using (var cmd = new NpgsqlCommand("UPDATE planilla.plus_salarial SET codigo = @c WHERE id = @id", cn))
        {
            cmd.Parameters.AddWithValue("c", Codigo("OTRO"));
            cmd.Parameters.AddWithValue("id", id);
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        // La descripcion si se puede corregir.
        await using var ok = new NpgsqlCommand("UPDATE planilla.plus_salarial SET descripcion = 'Corregida' WHERE id = @id", cn);
        ok.Parameters.AddWithValue("id", id);
        Assert.Equal(1, await ok.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Columna_cuelga_solo_de_un_plus_de_su_institucion()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("plus-fk-a");
        var b = await d.Institucion("plus-fk-b");
        var plusB = await InsertarPlus(b, Codigo("FK"));

        // Columna de la institucion A apuntando a un plus de B: la FK compuesta (plus_id, institucion_id) lo impide.
        await using (var cn = await ConexionApp(a))
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden) VALUES (@i, @p, 'Col', 'Numerico', 0)", cn))
        {
            cmd.Parameters.AddWithValue("i", a);
            cmd.Parameters.AddWithValue("p", plusB);
            Assert.Equal("23503", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).SqlState);
        }
        // En su propia institucion si entra.
        await using (var cn = await ConexionApp(b))
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden) VALUES (@i, @p, 'Col', 'Numerico', 0)", cn))
        {
            cmd.Parameters.AddWithValue("i", b);
            cmd.Parameters.AddWithValue("p", plusB);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }
    }
}
