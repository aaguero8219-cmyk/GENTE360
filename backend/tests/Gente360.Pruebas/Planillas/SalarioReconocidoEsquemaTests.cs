using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Pruebas.Integracion;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>Inc 38: reglas de BD de planilla.salario_reconocido (coherencia, unicidad viva, inmutabilidad, RLS, sin DELETE).</summary>
public class SalarioReconocidoEsquemaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static string Cod(string p) => (p + "_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();

    private sealed record Mundo(long Inst, long Usuario, long Escala);
    private sealed record Semilla(Mundo M, long Persona, long Categoria, long Accion);

    private sealed record Fila(string Resultado, string EsqAnt, string EsqNuevo, decimal MontoAnt, decimal MontoNuevo,
        decimal? CompAnt = null, decimal? CompProy = null, decimal? Global = null);

    private static readonly Fila Aumento = new("Aumento", "Compuesto", "Compuesto", 800000m, 840000m);

    private async Task<object?> Admin(string sql, params (string, object?)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        return await Escalar(cn, sql, ps);
    }

    private static async Task<object?> Escalar(NpgsqlConnection cn, string sql, params (string, object?)[] ps)
    {
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task<PostgresException> Falla(NpgsqlConnection cn, string sql, params (string, object?)[] ps)
    {
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
    }

    private async Task<NpgsqlConnection> App(long inst)
    {
        var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await Escalar(cn, "SELECT set_config('app.institucion_id', @i, false)", ("i", inst.ToString()));
        return cn;
    }

    private async Task<Mundo> CrearMundo()
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(Cod("SRC"));
        var u1 = await d.Usuario(inst, $"a{Guid.NewGuid():N}@sr.test", true);
        var u2 = await d.Usuario(inst, $"b{Guid.NewGuid():N}@sr.test", true);
        var u3 = await d.Usuario(inst, $"c{Guid.NewGuid():N}@sr.test", true);
        var escala = (long)(await Admin(@"INSERT INTO planilla.escala_salarial
            (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, creada_por, creada_en, enviada_por, enviada_en, resuelta_por, resuelta_en)
            VALUES (@i, 1, 'Aprobada', '2027-01-01', true, @c, now(), @v, now(), @r, now()) RETURNING id",
            ("i", inst), ("c", u1), ("v", u2), ("r", u3)))!;
        return new Mundo(inst, u1, escala);
    }

    /// <summary>Persona, categoria y una solicitud de accion (con su tipo y cadena) en la institucion del mundo.</summary>
    private async Task<Semilla> Sembrar(Mundo? mundo = null)
    {
        var m = mundo ?? await CrearMundo();
        var d = new DatosTenant(pg);
        await using var db = d.Admin();
        var persona = new Persona
        {
            InstitucionId = m.Inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "sr-" + Guid.NewGuid().ToString("N")[..10],
            Nombre = "N", PrimerApellido = "A", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(persona);
        var aprob = new TipoAprobacion { InstitucionId = m.Inst, Nombre = "Cadena" };
        db.TiposAprobacion.Add(aprob);
        await db.SaveChangesAsync();
        var tipo = new TipoAccionPersonal
        {
            InstitucionId = m.Inst, Nombre = "Aumento", Codigo = Cod("AE"), Clase = ClaseMovimiento.AumentoEscala, TipoAprobacionId = aprob.Id, Activo = true,
        };
        db.TiposAccionPersonal.Add(tipo);
        await db.SaveChangesAsync();
        var sol = new SolicitudAccionPersonal
        {
            InstitucionId = m.Inst, PersonaId = persona.Id, TipoAccionPersonalId = tipo.Id, Puesto = "P", Clase = "C", Jornada = "J",
            Condicion = Condicion.Propiedad, FechaEfectiva = new DateOnly(2027, 1, 1), Estado = EstadoSolicitudAccion.PendienteEnviar,
            SolicitadoPor = m.Usuario, FechaCreacion = DateTimeOffset.UtcNow, EscalaNumero = 1,
        };
        db.SolicitudesAccionPersonal.Add(sol);
        await db.SaveChangesAsync();
        var cat = (long)(await Admin(@"INSERT INTO categoria_salarial (institucion_id, codigo_categoria, tipo, vigente_desde, activo, profesional)
            VALUES (@i, @c, 'BaseMasPluses', '2020-01-01', true, false) RETURNING id", ("i", m.Inst), ("c", Cod("CAT"))))!;
        return new Semilla(m, persona.Id, cat, sol.Id);
    }

    private const string SqlInsertar = @"INSERT INTO planilla.salario_reconocido
        (institucion_id, accion_id, persona_id, categoria_salarial_id, nombramiento_id, escala_id, resultado, esquema_anterior, esquema_nuevo,
         monto_anterior, monto_nuevo, compuesto_anterior, compuesto_proyectado, monto_global_categoria, rige_desde, generado_por, generado_en)
        VALUES (@inst, @acc, @per, @cat, 1, @esc, @res, @ea, @en, @ma, @mn, @ca, @cp, @mg, '2027-01-01', @u, now()) RETURNING id";

    private static (string, object?)[] Params(Semilla s, Fila f, long? inst = null, long? accion = null) =>
    [
        ("inst", inst ?? s.M.Inst), ("acc", accion ?? s.Accion), ("per", s.Persona), ("cat", s.Categoria), ("esc", s.M.Escala),
        ("res", f.Resultado), ("ea", f.EsqAnt), ("en", f.EsqNuevo), ("ma", f.MontoAnt), ("mn", f.MontoNuevo),
        ("ca", f.CompAnt), ("cp", f.CompProy), ("mg", f.Global), ("u", s.M.Usuario),
    ];

    private static async Task<long> Insertar(NpgsqlConnection cn, Semilla s, Fila f) =>
        (long)(await Escalar(cn, SqlInsertar, Params(s, f)))!;

    [Fact]
    public async Task acepta_los_cuatro_resultados_coherentes()
    {
        var m = await CrearMundo();
        await using var cn = await App(m.Inst);
        foreach (var f in new[]
        {
            Aumento,
            new Fila("AumentoConTraslado", "Compuesto", "Global", 800000m, 1050000m, 1020000m, 1060000m, 1050000m),
            new Fila("Congelado", "Compuesto", "Compuesto", 800000m, 800000m, 1100000m, 1140000m, 1050000m),
            new Fila("Aumento", "Global", "Global", 1000000m, 1050000m),
        })
            Assert.True(await Insertar(cn, await Sembrar(m), f) > 0);
        Assert.Equal(4L, await Escalar(cn, "SELECT count(*) FROM planilla.salario_reconocido"));
    }

    [Fact]
    public async Task rechaza_incoherencias()
    {
        var m = await CrearMundo();
        await using var cn = await App(m.Inst);
        foreach (var f in new[]
        {
            new Fila("Congelado", "Compuesto", "Compuesto", 800000m, 810000m, 1100000m, 1140000m, 1050000m),
            new Fila("Aumento", "Compuesto", "Compuesto", 800000m, 800000m),
            new Fila("AumentoConTraslado", "Global", "Global", 800000m, 1050000m, 1020000m, 1060000m, 1050000m),
            new Fila("Aumento", "Compuesto", "Global", 800000m, 840000m),
            new Fila("Congelado", "Compuesto", "Compuesto", 800000m, 800000m),
        })
        {
            var s = await Sembrar(m);
            Assert.Equal("23514", (await Falla(cn, SqlInsertar, Params(s, f))).SqlState);
        }
    }

    [Fact]
    public async Task una_sola_viva_por_escala_persona_categoria()
    {
        var s = await Sembrar();
        var otraAccion = (await Sembrar(s.M)).Accion;
        await using var cn = await App(s.M.Inst);
        var primera = await Insertar(cn, s, Aumento);
        var ex = await Falla(cn, SqlInsertar, Params(s, Aumento, accion: otraAccion));
        Assert.Equal("23505", ex.SqlState);
        Assert.Equal("ux_salario_reconocido_escala_persona", ex.ConstraintName);

        await Escalar(cn, "UPDATE planilla.salario_reconocido SET anulado_en = now() WHERE id = @id", ("id", primera));
        Assert.NotNull(await Escalar(cn, SqlInsertar, Params(s, Aumento, accion: otraAccion)));
    }

    [Fact]
    public async Task aplicada_no_se_edita()
    {
        var s = await Sembrar();
        await using var cn = await App(s.M.Inst);
        var id = await Insertar(cn, s, Aumento);
        await Escalar(cn, "UPDATE planilla.salario_reconocido SET aplicado_en = now(), aplicado_por = @u WHERE id = @id", ("u", s.M.Usuario), ("id", id));
        foreach (var sql in new[]
        {
            "UPDATE planilla.salario_reconocido SET monto_nuevo = 850000 WHERE id = @id",
            "UPDATE planilla.salario_reconocido SET aplicado_en = now() WHERE id = @id",
            "UPDATE planilla.salario_reconocido SET anulado_en = now() WHERE id = @id",
        })
            Assert.Equal("23514", (await Falla(cn, sql, ("id", id))).SqlState);

        // Una no aplicada se anula; ya anulada, no admite nada mas.
        var s2 = await Sembrar(s.M);
        var id2 = await Insertar(cn, s2, Aumento);
        await Escalar(cn, "UPDATE planilla.salario_reconocido SET anulado_en = now() WHERE id = @id", ("id", id2));
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET aplicado_en = now() WHERE id = @id", ("id", id2))).SqlState);
        // Sin aplicar, tampoco se cambia otra columna.
        var s3 = await Sembrar(s.M);
        var id3 = await Insertar(cn, s3, Aumento);
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET monto_nuevo = 850000 WHERE id = @id", ("id", id3))).SqlState);
    }

    [Fact]
    public async Task vinculo_del_traslado_solo_al_aplicar_y_restituido_desde_una_vez()
    {
        // Decision del usuario (2026-12-31): el traslado guarda sus perfiles y pluses cerrados al aplicarse, y el acotamiento al
        // tramo ganado marca restituido_desde una sola vez (posterior a rige_desde).
        var s = await Sembrar();
        var d = new DatosTenant(pg);
        var otro = await d.Usuario(s.M.Inst, $"p{Guid.NewGuid():N}@sr.test", true);
        async Task<long> Perfil(string esquema, string desde, string? hasta) => (long)(await Admin(@"INSERT INTO planilla.perfil_pago
            (institucion_id, persona_id, esquema, respaldo, vigente_desde, vigente_hasta, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
            VALUES (@i, @p, @e, 'R', @d::date, @h::date, 'Aprobado', @u, now(), @r, now()) RETURNING id",
            ("i", s.M.Inst), ("p", s.Persona), ("e", esquema), ("d", desde), ("h", hasta), ("u", s.M.Usuario), ("r", otro)))!;
        var anterior = await Perfil("Compuesto", "2020-01-01", "2027-01-01");
        var global = await Perfil("Global", "2027-01-01", null);
        await using var cn = await App(s.M.Inst);
        const string Aplicar = @"UPDATE planilla.salario_reconocido SET aplicado_en = now(), perfil_anterior_id = @a, perfil_global_id = @g,
            componentes_cerrados = '{}'::bigint[] WHERE id = @id";

        // Un Aumento no lleva vinculo de traslado.
        var aumento = await Insertar(cn, s, Aumento);
        Assert.Equal("23514", (await Falla(cn, Aplicar, ("a", anterior), ("g", global), ("id", aumento))).SqlState);

        var s2 = await Sembrar(s.M);
        var traslado = await Insertar(cn, s2, new Fila("AumentoConTraslado", "Compuesto", "Global", 800000m, 1050000m, 1020000m, 1060000m, 1050000m));
        await Escalar(cn, Aplicar, ("a", anterior), ("g", global), ("id", traslado));
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET restituido_desde = '2027-01-01' WHERE id = @id", ("id", traslado))).SqlState);
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET perfil_global_id = NULL WHERE id = @id", ("id", traslado))).SqlState);
        await Escalar(cn, "UPDATE planilla.salario_reconocido SET restituido_desde = '2027-02-01' WHERE id = @id", ("id", traslado));
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET restituido_desde = '2027-03-01' WHERE id = @id", ("id", traslado))).SqlState);
    }

    [Fact]
    public async Task rls_aisla_y_rechaza_escritura_cruzada()
    {
        var a = await Sembrar();
        var b = await Sembrar();
        await using (var cnA = await App(a.M.Inst))
            await Insertar(cnA, a, Aumento);
        await using var cnB = await App(b.M.Inst);
        Assert.Equal(0L, await Escalar(cnB, "SELECT count(*) FROM planilla.salario_reconocido WHERE institucion_id = @i", ("i", a.M.Inst)));
        var a2 = await Sembrar(a.M);
        Assert.Equal("42501", (await Falla(cnB, SqlInsertar, Params(a2, Aumento))).SqlState);
    }

    [Fact]
    public async Task no_cuelga_de_accion_de_otra_institucion()
    {
        var a = await Sembrar();
        var b = await Sembrar();
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        Assert.Equal("23503", (await Falla(cn, SqlInsertar, Params(a, Aumento, accion: b.Accion))).SqlState);
    }

    [Fact]
    public async Task la_app_no_puede_borrar()
    {
        var s = await Sembrar();
        await using var cn = await App(s.M.Inst);
        await Insertar(cn, s, Aumento);
        Assert.Equal("42501", (await Falla(cn, "DELETE FROM planilla.salario_reconocido")).SqlState);
    }
}
