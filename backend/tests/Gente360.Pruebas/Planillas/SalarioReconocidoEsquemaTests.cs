using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Instituciones;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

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
    public async Task aplicada_se_anula_una_sola_vez_y_con_motivo()
    {
        // Decision del usuario (2027-01-01): la reversion anula una fila YA aplicada, con motivo propio; anulada, es definitiva.
        var s = await Sembrar();
        await using var cn = await App(s.M.Inst);
        var id = await Insertar(cn, s, Aumento);
        await Escalar(cn, "UPDATE planilla.salario_reconocido SET aplicado_en = now() WHERE id = @id", ("id", id));
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET anulado_en = now(), motivo_anulacion = ' ' WHERE id = @id", ("id", id))).SqlState);
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET anulado_en = now(), motivo_anulacion = 'M', monto_nuevo = 850000 WHERE id = @id", ("id", id))).SqlState);
        await Escalar(cn, "UPDATE planilla.salario_reconocido SET anulado_en = now(), motivo_anulacion = 'M' WHERE id = @id", ("id", id));
        Assert.NotNull(await Escalar(cn, "SELECT aplicado_en FROM planilla.salario_reconocido WHERE id = @id", ("id", id)));
        foreach (var sql in new[]
        {
            "UPDATE planilla.salario_reconocido SET motivo_anulacion = 'Otro' WHERE id = @id",
            "UPDATE planilla.salario_reconocido SET anulado_en = now() WHERE id = @id",
            "UPDATE planilla.salario_reconocido SET restituido_desde = '2027-02-01' WHERE id = @id",
        })
            Assert.Equal("23514", (await Falla(cn, sql, ("id", id))).SqlState);
        // Motivo sin anular: no.
        var s2 = await Sembrar(s.M);
        var id2 = await Insertar(cn, s2, Aumento);
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET motivo_anulacion = 'M' WHERE id = @id", ("id", id2))).SqlState);
    }

    [Fact]
    public async Task nombramiento_aplicado_solo_al_aplicar_y_una_vez()
    {
        // Revision C-1: el nombramiento con el que la fila se aplico se fija al aplicar y no cambia despues.
        var s = await Sembrar();
        await using var cn = await App(s.M.Inst);
        var id = await Insertar(cn, s, Aumento);
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET nombramiento_aplicado_id = 7 WHERE id = @id", ("id", id))).SqlState);
        await Escalar(cn, "UPDATE planilla.salario_reconocido SET aplicado_en = now(), nombramiento_aplicado_id = 7 WHERE id = @id", ("id", id));
        Assert.Equal("23514", (await Falla(cn, "UPDATE planilla.salario_reconocido SET nombramiento_aplicado_id = 8 WHERE id = @id", ("id", id))).SqlState);
        Assert.Equal(7L, await Escalar(cn, "SELECT nombramiento_aplicado_id FROM planilla.salario_reconocido WHERE id = @id", ("id", id)));
    }

    // ---------------------------------------------------------------- perfil_pago Anulado (Inc38PerfilPagoAnulado)

    private async Task<(Semilla S, long Otro)> PerfilBase()
    {
        var s = await Sembrar();
        var otro = await new DatosTenant(pg).Usuario(s.M.Inst, $"p{Guid.NewGuid():N}@sr.test", true);
        return (s, otro);
    }

    private async Task<long> Perfil(Semilla s, long resuelve, string estado, string desde, string? hasta = null) => (long)(await Admin(@"INSERT INTO planilla.perfil_pago
        (institucion_id, persona_id, esquema, respaldo, vigente_desde, vigente_hasta, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
        VALUES (@i, @p, 'Global', 'R', @d::date, @h::date, @e, @u, now(), @r, now()) RETURNING id",
        ("i", s.M.Inst), ("p", s.Persona), ("d", desde), ("h", hasta), ("e", estado), ("u", s.M.Usuario),
        ("r", estado == "Propuesto" ? null : resuelve)))!;

    private const string Anular = "UPDATE planilla.perfil_pago SET estado = 'Anulado', anulado_en = now(), anulado_por = @u, motivo_anulacion = 'Reversion' WHERE id = @id";

    private static readonly Fila Traslado = new("AumentoConTraslado", "Compuesto", "Global", 800000m, 1050000m, 1020000m, 1060000m, 1050000m);

    /// <summary>
    /// Fila de salario de un traslado (rige 2027-01-01) aplicada con el Global dado (y un Compuesto anterior) y, si se pide, ya
    /// revertida (anulada con motivo): la BD solo deja anular el Global de un traslado revertido (revision M-1).
    /// </summary>
    private async Task<long> FilaTraslado(Semilla s, long resuelve, long global, bool revertida = true)
    {
        var anterior = (long)(await Admin(@"INSERT INTO planilla.perfil_pago
            (institucion_id, persona_id, esquema, respaldo, vigente_desde, vigente_hasta, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
            VALUES (@i, @p, 'Compuesto', 'R', '2020-01-01', '2027-01-01', 'Aprobado', @u, now(), @r, now()) RETURNING id",
            ("i", s.M.Inst), ("p", s.Persona), ("u", s.M.Usuario), ("r", resuelve)))!;
        await using var cn = await App(s.M.Inst);
        var id = await Insertar(cn, s, Traslado);
        await Escalar(cn, @"UPDATE planilla.salario_reconocido SET aplicado_en = now(), perfil_anterior_id = @a, perfil_global_id = @g,
            componentes_cerrados = '{}'::bigint[] WHERE id = @id", ("a", anterior), ("g", global), ("id", id));
        if (revertida)
            await Escalar(cn, "UPDATE planilla.salario_reconocido SET anulado_en = now(), motivo_anulacion = 'M' WHERE id = @id", ("id", id));
        return anterior;
    }

    [Fact]
    public async Task perfil_solo_se_anula_si_es_el_global_abierto_de_un_traslado_revertido()
    {
        // Revision M-1: el rol de la aplicacion no puede anular cualquier perfil aprobado por SQL directo.
        var (s, otro) = await PerfilBase();
        var global = await Perfil(s, otro, "Aprobado", "2027-01-01");
        await using (var cn0 = await App(s.M.Inst)) // Sin fila de traslado: no.
            Assert.Equal("23514", (await Falla(cn0, Anular, ("u", s.M.Usuario), ("id", global))).SqlState);
        // Con la fila aplicada pero NO revertida: no.
        var anterior = await FilaTraslado(s, otro, global, revertida: false);
        await using var cn = await App(s.M.Inst);
        Assert.Equal("23514", (await Falla(cn, Anular, ("u", s.M.Usuario), ("id", global))).SqlState);
        // El perfil anterior (Compuesto, cerrado) nunca.
        Assert.Equal("23514", (await Falla(cn, Anular, ("u", s.M.Usuario), ("id", anterior))).SqlState);
        // Revertida la fila: el Global abierto si.
        await Escalar(cn, "UPDATE planilla.salario_reconocido SET anulado_en = now(), motivo_anulacion = 'M' WHERE perfil_global_id = @g", ("g", global));
        await Escalar(cn, Anular, ("u", s.M.Usuario), ("id", global));

        // Un Global de traslado revertido pero ya cerrado a mano: no.
        await cn.CloseAsync();
        var (s2, otro2) = await PerfilBase();
        var cerrado = await Perfil(s2, otro2, "Aprobado", "2027-01-01", "2027-06-01");
        await FilaTraslado(s2, otro2, cerrado);
        await using var cn2 = await App(s2.M.Inst);
        Assert.Equal("23514", (await Falla(cn2, Anular, ("u", s2.M.Usuario), ("id", cerrado))).SqlState);
    }

    [Fact]
    public async Task perfil_aprobado_se_anula_una_sola_vez_y_queda_definitivo()
    {
        var (s, otro) = await PerfilBase();
        var id = await Perfil(s, otro, "Aprobado", "2027-01-01");
        await FilaTraslado(s, otro, id);
        await using var cn = await App(s.M.Inst);
        await Escalar(cn, Anular, ("u", s.M.Usuario), ("id", id));
        Assert.Equal("Anulado", await Escalar(cn, "SELECT estado FROM planilla.perfil_pago WHERE id = @id", ("id", id)));
        foreach (var sql in new[]
        {
            "UPDATE planilla.perfil_pago SET motivo_anulacion = 'Otro' WHERE id = @id",
            "UPDATE planilla.perfil_pago SET estado = 'Aprobado', anulado_en = NULL, anulado_por = NULL, motivo_anulacion = NULL WHERE id = @id",
            "UPDATE planilla.perfil_pago SET vigente_hasta = '2027-02-01' WHERE id = @id",
        })
            Assert.Equal("23514", (await Falla(cn, sql, ("id", id))).SqlState);
        // Anulado no cuenta en la exclusion: otro aprobado en las mismas fechas entra.
        Assert.True(await Perfil(s, otro, "Aprobado", "2027-01-01") > 0);
    }

    [Fact]
    public async Task perfil_solo_se_anula_desde_aprobado_y_sin_cambiar_nada_mas()
    {
        var (s, otro) = await PerfilBase();
        var aprobado = await Perfil(s, otro, "Aprobado", "2027-01-01");
        await FilaTraslado(s, otro, aprobado);
        var propuesto = await Perfil(s, otro, "Propuesto", "2027-06-01");
        await using var cn = await App(s.M.Inst);
        Assert.Equal("23514", (await Falla(cn, Anular, ("u", s.M.Usuario), ("id", propuesto))).SqlState);
        Assert.Equal("23514", (await Falla(cn,
            "UPDATE planilla.perfil_pago SET estado = 'Anulado', anulado_en = now(), motivo_anulacion = 'R', respaldo = 'Otro' WHERE id = @id", ("id", aprobado))).SqlState);
        Assert.Equal("23514", (await Falla(cn,
            "UPDATE planilla.perfil_pago SET estado = 'Anulado', anulado_en = now(), motivo_anulacion = 'R', vigente_hasta = '2027-03-01' WHERE id = @id", ("id", aprobado))).SqlState);
        // Nunca se inserta Anulado.
        Assert.Equal("23514", (await Falla(cn, @"INSERT INTO planilla.perfil_pago
            (institucion_id, persona_id, esquema, respaldo, vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en, anulado_en, motivo_anulacion)
            VALUES (@i, @p, 'Global', 'R', '2028-01-01', 'Anulado', @u, now(), @r, now(), now(), 'M')",
            ("i", s.M.Inst), ("p", s.Persona), ("u", s.M.Usuario), ("r", otro))).SqlState);
        // El perfil aprobado sigue intacto y se puede cerrar como siempre.
        await Escalar(cn, "UPDATE planilla.perfil_pago SET vigente_hasta = '2027-03-01' WHERE id = @id", ("id", aprobado));
    }

    [Fact]
    public async Task perfil_anulacion_coherente()
    {
        var (s, otro) = await PerfilBase();
        var aprobado = await Perfil(s, otro, "Aprobado", "2027-01-01");
        await FilaTraslado(s, otro, aprobado);
        await using var cn = await App(s.M.Inst);
        var sinMotivo = await Falla(cn, "UPDATE planilla.perfil_pago SET estado = 'Anulado', anulado_en = now() WHERE id = @id", ("id", aprobado));
        Assert.Equal(("23514", "ck_perfil_pago_anulacion"), (sinMotivo.SqlState, sinMotivo.ConstraintName));
        var sinFecha = await Falla(cn, "UPDATE planilla.perfil_pago SET estado = 'Anulado', motivo_anulacion = 'R' WHERE id = @id", ("id", aprobado));
        Assert.Equal(("23514", "ck_perfil_pago_anulacion"), (sinFecha.SqlState, sinFecha.ConstraintName));
        var datosSinAnular = await Falla(cn, @"INSERT INTO planilla.perfil_pago
            (institucion_id, persona_id, esquema, respaldo, vigente_desde, estado, propuesto_por, propuesto_en, motivo_anulacion)
            VALUES (@i, @p, 'Global', 'R', '2028-01-01', 'Propuesto', @u, now(), 'M')", ("i", s.M.Inst), ("p", s.Persona), ("u", s.M.Usuario));
        Assert.Equal(("23514", "ck_perfil_pago_anulacion"), (datosSinAnular.SqlState, datosSinAnular.ConstraintName));
    }

    [Fact]
    public async Task perfil_anulado_aislado_por_institucion()
    {
        var (a, otroA) = await PerfilBase();
        var (b, _) = await PerfilBase();
        var id = await Perfil(a, otroA, "Aprobado", "2027-01-01");
        await FilaTraslado(a, otroA, id);
        await using (var cnA = await App(a.M.Inst))
            await Escalar(cnA, Anular, ("u", a.M.Usuario), ("id", id));
        await using (var cnB = await App(b.M.Inst))
        {
            Assert.Equal(0L, await Escalar(cnB, "SELECT count(*) FROM planilla.perfil_pago WHERE id = @id", ("id", id)));
            await using var cmd = new NpgsqlCommand("UPDATE planilla.perfil_pago SET motivo_anulacion = 'X' WHERE id = @id", cnB);
            cmd.Parameters.AddWithValue("id", id);
            Assert.Equal(0, await cmd.ExecuteNonQueryAsync());
        }
        await using var cnA2 = await App(a.M.Inst);
        Assert.Equal(1L, await Escalar(cnA2, "SELECT count(*) FROM planilla.perfil_pago WHERE id = @id AND estado = 'Anulado'", ("id", id)));
    }

    [Fact]
    public async Task migracion_perfil_anulado_baja_y_sube()
    {
        // Contenedor propio: Down de Inc38PerfilPagoAnulado falla claro con perfiles anulados y, sin ellos, restaura Inc33.
        await using var contenedor = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await contenedor.StartAsync();
        var cadena = contenedor.GetConnectionString();
        long inst, persona;
        await using (var general = new Gente360DbContext(new DbContextOptionsBuilder<Gente360DbContext>().UseNpgsql(cadena).Options))
        {
            await general.Database.MigrateAsync();
            var i = new Institucion { Codigo = "mig-pp", Nombre = "x", Tipo = TipoInstitucion.Publico, PaqueteNormativo = "x" };
            general.Instituciones.Add(i);
            await general.SaveChangesAsync();
            var per = new Persona
            {
                InstitucionId = i.Id, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = "1", Nombre = "N", PrimerApellido = "A",
                Estado = EstadoPersona.Activo, FechaIngreso = new(2020, 1, 1), FechaBaseAntiguedad = new(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
            };
            general.Personas.Add(per);
            await general.SaveChangesAsync();
            (inst, persona) = (i.Id, per.Id);
        }
        await using var pl = new PlanillasDbContext(new DbContextOptionsBuilder<PlanillasDbContext>()
            .UseNpgsql(cadena, n => n.MigrationsHistoryTable(PlanillasDbContext.TablaHistorial, PlanillasDbContext.Esquema)).Options);
        var migrador = pl.GetService<IMigrator>();
        await migrador.MigrateAsync();

        await using var cn = new NpgsqlConnection(cadena);
        await cn.OpenAsync();
        var perfil = (long)(await Escalar(cn, @"INSERT INTO planilla.perfil_pago
            (institucion_id, persona_id, esquema, respaldo, vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
            VALUES (@i, @p, 'Global', 'R', '2027-01-01', 'Aprobado', 1, now(), 2, now()) RETURNING id", ("i", inst), ("p", persona)))!;
        // Superusuario de un contenedor desechable: sin triggers (replica) para no sembrar la accion y su fila de salario.
        await Escalar(cn, "SET session_replication_role = replica");
        await Escalar(cn, "UPDATE planilla.perfil_pago SET estado = 'Anulado', anulado_en = now(), motivo_anulacion = 'R' WHERE id = @id", ("id", perfil));
        await Escalar(cn, "SET session_replication_role = origin");

        const string Previa = "20270101034140_Inc38SalarioReconocido";
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => migrador.MigrateAsync(Previa));
        Assert.Contains("Inc38PerfilPagoAnulado", (ex as PostgresException ?? ex.InnerException as PostgresException)?.MessageText ?? ex.Message);
        Assert.Equal(1L, await Escalar(cn, "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'planilla' AND table_name = 'perfil_pago' AND column_name = 'anulado_en'"));

        await Escalar(cn, "DELETE FROM planilla.perfil_pago WHERE id = @id", ("id", perfil)); // el superusuario del contenedor de prueba
        await migrador.MigrateAsync(Previa);
        Assert.Equal(0L, await Escalar(cn, "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'planilla' AND table_name = 'perfil_pago' AND column_name IN ('anulado_en', 'anulado_por', 'motivo_anulacion')"));
        Assert.Equal("proteger_aprobado", await Escalar(cn, @"SELECT p.proname FROM pg_trigger t JOIN pg_proc p ON p.oid = t.tgfoid
            WHERE t.tgname = 'tr_perfil_pago_aprobado'"));
        Assert.Equal(0L, await Escalar(cn, "SELECT count(*) FROM pg_proc WHERE proname = 'proteger_perfil_pago'"));
        var estados = (string)(await Escalar(cn, "SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_perfil_pago_estado'"))!;
        Assert.Contains("Rechazado", estados);
        Assert.DoesNotContain("Anulado", estados);
        Assert.Equal(0L, await Escalar(cn, "SELECT count(*) FROM pg_constraint WHERE conname = 'ck_perfil_pago_anulacion'"));

        await migrador.MigrateAsync();
        Assert.Equal(3L, await Escalar(cn, "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'planilla' AND table_name = 'perfil_pago' AND column_name IN ('anulado_en', 'anulado_por', 'motivo_anulacion')"));
        Assert.Equal("proteger_perfil_pago", await Escalar(cn, @"SELECT p.proname FROM pg_trigger t JOIN pg_proc p ON p.oid = t.tgfoid
            WHERE t.tgname = 'tr_perfil_pago_aprobado'"));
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
