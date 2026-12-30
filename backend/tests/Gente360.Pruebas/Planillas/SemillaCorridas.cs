using Gente360.Infraestructura.Planillas.Motor;
using Gente360.Pruebas.Integracion;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Siembra de las pruebas de corridas (Inc 35 Task 7): parametros nacionales aprobados (los de referencia 2027; son globales, por eso cada
/// clase usa su propio contenedor), concepto base, escala aprobada por categoria y periodo de marzo 2027.
/// </summary>
public sealed class SemillaCorridas(PostgresFixture pg)
{
    public SemillaInsumos S { get; } = new(pg);
    private int _n;
    private static readonly SemaphoreSlim Candado = new(1, 1);

    /// <summary>Parametros de referencia aprobados desde 2020 (una vez por base).</summary>
    public async Task Parametros(long u, long r)
    {
        await Candado.WaitAsync();
        try
        {
            await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
            await cn.OpenAsync();
            await using (var q = new NpgsqlCommand("SELECT count(*) FROM planilla.parametro_nacional WHERE codigo = 'SEM_OBRERO'", cn))
                if ((long)(await q.ExecuteScalarAsync())! > 0) return;
            await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
            var filas = new List<(string Codigo, string Tipo, string Valor)>();
            void Tasa(string c, string t) => filas.Add((c, "Tasa", $"{{\"tasa\": \"{t}\"}}"));
            void Monto(string c, string m) => filas.Add((c, "Monto", $"{{\"monto\": \"{m}\"}}"));
            Tasa("SEM_OBRERO", "0.0550"); Tasa("IVM_OBRERO", "0.0433"); Tasa("BP_OBRERO", "0.0100");
            Tasa("SEM_PATRONO", "0.0925"); Tasa("IVM_PATRONO", "0.0558"); Tasa("BP_PATRONO", "0.0025"); Tasa("ASIGNACIONES_FAMILIARES", "0.0500");
            Tasa("IMAS", "0.0050"); Tasa("INA", "0.0150"); Tasa("BP_PATRONO_LPT", "0.0025"); Tasa("FCL", "0.0150"); Tasa("OPC", "0.0200"); Tasa("INS_LPT", "0.0100");
            Tasa("PENSION_TOPE", "0.50"); Tasa("EMBARGO_FRACCION_1", "0.125"); Tasa("EMBARGO_FRACCION_2", "0.25");
            Monto("EMBARGO_MULTIPLO", "3.00"); Monto("MINIMO_INEMBARGABLE", "284730.00");
            Monto("RENTA_CREDITO_HIJO", "1720.00"); Monto("RENTA_CREDITO_CONYUGE", "2600.00");
            filas.Add(("RENTA_TRAMOS", "Tramos", @"{""tramos"": [
                {""desde"": ""0.00"", ""hasta"": ""923000.00"", ""tasa"": ""0""},
                {""desde"": ""923000.00"", ""hasta"": ""1354000.00"", ""tasa"": ""0.10""},
                {""desde"": ""1354000.00"", ""hasta"": ""2377000.00"", ""tasa"": ""0.15""},
                {""desde"": ""2377000.00"", ""hasta"": ""4753000.00"", ""tasa"": ""0.20""},
                {""desde"": ""4753000.00"", ""hasta"": null, ""tasa"": ""0.25""}]}"));
            foreach (var (codigo, tipo, valor) in filas)
            {
                await using var c = new NpgsqlCommand(@"INSERT INTO planilla.parametro_nacional (codigo, tipo, valor, vigente_desde, norma, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
                    VALUES (@c, @t, @v::jsonb, '2020-01-01', 'Norma de prueba', 'Aprobado', @u, now(), @r, now())", cn);
                c.Parameters.AddWithValue("c", codigo); c.Parameters.AddWithValue("t", tipo); c.Parameters.AddWithValue("v", valor);
                c.Parameters.AddWithValue("u", u); c.Parameters.AddWithValue("r", r);
                await c.ExecuteNonQueryAsync();
            }
        }
        finally { Candado.Release(); }
    }

    /// <summary>Concepto con version aprobada vigente desde 2020; <paramref name="clase"/> != null lo hace de naturaleza Rebajo.</summary>
    public async Task<long> Concepto(SemillaInsumos.Entorno e, string codigo, string? clase = null)
    {
        var id = await S.Escalar<long>(
            "INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, origen, clase_rebajo, creado_por, creado_en) VALUES (@i, @c, @c, @n, 'General', @k, @u, now()) RETURNING id",
            ("i", e.Inst), ("c", codigo), ("n", clase is null ? "Pago" : "Rebajo"), ("k", (object?)clase ?? DBNull.Value), ("u", e.Calc));
        await S.Ejecutar(@"INSERT INTO planilla.concepto_version (institucion_id, concepto_id, version, cotiza, grava_renta, suma_aguinaldo,
                               suma_salario_escolar, permite_salario_global, tipo_calculo, orden, norma, vigente_desde, estado, propuesto_por, propuesto_en,
                               resuelto_por, resuelto_en)
                             VALUES (@i, @c, 1, @k, @k, true, true, true, 'MontoMensual', 1, 'Norma', DATE '2020-01-01', 'Aprobado', @u, now(), @v, now())",
            ("i", e.Inst), ("c", id), ("k", clase is null), ("u", e.Calc), ("v", e.Rev));
        return id;
    }

    /// <summary>Linea de la escala aprobada del 2027-01-01 (la crea si falta) para la categoria.</summary>
    public async Task Escala(SemillaInsumos.Entorno e, long categoria, decimal monto)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
        long id;
        await using (var q = new NpgsqlCommand("SELECT id FROM planilla.escala_salarial WHERE institucion_id = @i AND estado = 'Aprobada' AND fecha_aplicacion = DATE '2027-01-01'", cn))
        {
            q.Parameters.AddWithValue("i", e.Inst);
            id = (await q.ExecuteScalarAsync()) is long ex ? ex : 0;
        }
        if (id == 0)
        {
            var u2 = await e.D.Usuario(e.Inst, $"b{Guid.NewGuid():N}@e.test", true);
            var u3 = await e.D.Usuario(e.Inst, $"c{Guid.NewGuid():N}@e.test", true);
            await using var c1 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial
                (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, creada_por, creada_en, enviada_por, enviada_en, resuelta_por, resuelta_en)
                VALUES (@i, @n, 'Aprobada', DATE '2027-01-01', false, @c, now(), @v, now(), @r, now()) RETURNING id", cn);
            c1.Parameters.AddWithValue("i", e.Inst); c1.Parameters.AddWithValue("n", Interlocked.Increment(ref _n));
            c1.Parameters.AddWithValue("c", e.Calc); c1.Parameters.AddWithValue("v", u2); c1.Parameters.AddWithValue("r", u3);
            id = (long)(await c1.ExecuteScalarAsync())!;
        }
        await using var c2 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial_linea
            (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, monto_base, monto_global, ajustada_a_mano)
            VALUES (@i, @e, @c, false, 'BaseMasPluses', @b, NULL, false)", cn);
        c2.Parameters.AddWithValue("i", e.Inst); c2.Parameters.AddWithValue("e", id); c2.Parameters.AddWithValue("c", categoria); c2.Parameters.AddWithValue("b", monto);
        await c2.ExecuteNonQueryAsync();
    }

    /// <summary>Institucion con parametros, concepto base y <paramref name="personas"/> personas con escala de 800.000 (sin escala las de <paramref name="sinEscala"/>).</summary>
    public async Task<(SemillaInsumos.Entorno E, List<SemillaInsumos.PersonaSembrada> P, long Periodo)> Mundo(string codigo, int personas, params int[] sinEscala)
    {
        var e = await S.Institucion(codigo);
        await Parametros(e.Calc, e.Rev);
        await Concepto(e, ArmadorInsumosPersona.CodigoConceptoBase);
        var lista = new List<SemillaInsumos.PersonaSembrada>();
        for (var k = 0; k < personas; k++)
        {
            var p = await S.Persona(e);
            if (!sinEscala.Contains(k)) await Escala(e, p.CategoriaId!.Value, 800_000m);
            lista.Add(p);
        }
        var periodo = await S.Periodo(e);
        return (e, lista, periodo);
    }
}
