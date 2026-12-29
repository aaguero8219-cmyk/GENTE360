using Gente360.Dominio.Asistencia;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Seguridad;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Siembra de apoyo del Inc 33.2 Task 4 (datos faltantes y aviso de corte): institucion con planillas, usuarios de planilla y
/// personas con nombramiento, plaza, categoria, jornada, esquema salarial, cuenta y calendario. Gente 360 por EF admin;
/// planilla por SQL admin con las columnas de main.
/// </summary>
public sealed class SemillaInsumos(PostgresFixture pg)
{
    /// <summary>Monto de la plaza misma (solo se usa si la plaza no tiene movimientos).</summary>
    public const decimal MontoPlaza = 999111.00m;

    /// <summary>Monto del movimiento de creacion de la plaza (2027-01-01).</summary>
    public const decimal MontoMovimiento = 850222.00m;

    /// <summary>Monto de los pluses y novedades manuales sembrados (nunca debe aparecer en un mensaje).</summary>
    public const decimal MontoPlus = 45678.91m;

    public const decimal MontoNovedad = 777333.00m;

    public static readonly DateOnly Desde = new(2027, 1, 1);
    public static readonly DateOnly Fecha = new(2027, 3, 15);

    /// <summary>Cuenta de prueba (se guarda cifrada).</summary>
    public const string Iban = "CR05015202001026284066";

    private static readonly IProtectorCuentas Protector =
        new ProtectorCuentas(new EphemeralDataProtectionProvider(), NullLogger<ProtectorCuentas>.Instance);

    public sealed record Entorno(DatosTenant D, long Inst, string Codigo, long Calc, long Rev, long Ver, HttpClient CVer);

    public sealed record Opciones(bool ConPlaza = true, bool ConCategoria = true, bool ConJornada = true, bool ConPerfil = true,
        string Esquema = "Compuesto", bool ConCuenta = true, bool ConHistorial = true, TipoCategoriaSalarial TipoCategoria = TipoCategoriaSalarial.BaseMasPluses,
        DateOnly? VigenciaDesde = null, DateOnly? VigenciaHasta = null, bool MontoEnPlaza = true);

    public sealed record PersonaSembrada(long Id, long NombramientoId, long? PlazaId, long? CategoriaId, string Nombre);

    private int _n;

    public async Task<Entorno> Institucion(string codigo, bool planillas = true)
    {
        var d = new DatosTenant(pg);
        var inst = await d.Institucion(codigo);
        if (planillas)
            await using (var db = d.Admin())
                await db.Database.ExecuteSqlRawAsync("UPDATE institucion SET modulos = '[\"expediente\", \"planillas\"]'::jsonb WHERE id = {0}", inst);
        var calc = await d.UsuarioPlanilla(inst, $"calc@{codigo}.test", "ver", "calcular");
        var rev = await d.UsuarioPlanilla(inst, $"rev@{codigo}.test", "ver", "revisar");
        var ver = await d.UsuarioPlanilla(inst, $"ver@{codigo}.test", "ver");
        return new Entorno(d, inst, codigo, calc, rev, ver, d.Cliente(ver, inst));
    }

    public async Task<PersonaSembrada> Persona(Entorno e, Opciones? o = null, string? identificacion = null)
    {
        o ??= new Opciones();
        var n = Interlocked.Increment(ref _n);
        var sufijo = $"{e.Codigo}-{n}";
        await using var db = e.D.Admin();
        var persona = new Persona
        {
            InstitucionId = e.Inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = identificacion ?? "9-" + sufijo,
            Nombre = "Persona" + n, PrimerApellido = "Prueba", Estado = EstadoPersona.Activo, FechaIngreso = new DateOnly(2020, 1, 1),
            FechaBaseAntiguedad = new DateOnly(2020, 1, 1), FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(persona);
        Jornada? jornada = null;
        if (o.ConJornada)
        {
            jornada = new Jornada { InstitucionId = e.Inst, Nombre = "Completa " + sufijo, Codigo = "J" + sufijo, Proporcion = 1m };
            db.Jornadas.Add(jornada);
        }
        CategoriaSalarial? cat = null;
        if (o.ConCategoria)
        {
            cat = new CategoriaSalarial { InstitucionId = e.Inst, CodigoCategoria = "CAT-" + sufijo, Tipo = o.TipoCategoria, SalarioBase = 123456m };
            db.CategoriasSalariales.Add(cat);
        }
        await db.SaveChangesAsync();

        Plaza? plaza = null;
        if (o.ConPlaza)
        {
            plaza = new Plaza
            {
                InstitucionId = e.Inst, Numero = "PZ-" + sufijo, Clase = "Profesional", Jornada = "Completa", JornadaId = jornada?.Id,
                Condicion = Condicion.Propiedad, Estado = EstadoPlaza.Activa, CategoriaSalarialId = cat?.Id, MontoBase = o.MontoEnPlaza ? MontoPlaza : null,
                FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Plazas.Add(plaza);
            await db.SaveChangesAsync();
            if (o.ConHistorial)
                await Movimiento(e, plaza.Id, Desde, MontoMovimiento);
        }

        var nombramiento = new Nombramiento
        {
            InstitucionId = e.Inst, PersonaId = persona.Id, Puesto = "Analista", Clase = "Profesional", Jornada = "Completa", JornadaId = jornada?.Id,
            Condicion = Condicion.Propiedad, PlazaId = plaza?.Id, VigenciaDesde = o.VigenciaDesde ?? Desde, VigenciaHasta = o.VigenciaHasta,
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Nombramientos.Add(nombramiento);
        await db.SaveChangesAsync();

        if (o.ConPerfil) await Perfil(e, persona.Id, o.Esquema);
        if (o.ConCuenta) await Cuenta(e, persona.Id);
        return new PersonaSembrada(persona.Id, nombramiento.Id, plaza?.Id, cat?.Id, "Persona" + n + " Prueba");
    }

    public async Task Movimiento(Entorno e, long plazaId, DateOnly fecha, decimal monto)
    {
        await using var db = e.D.Admin();
        db.MovimientosPlaza.Add(new MovimientoPlaza
        {
            InstitucionId = e.Inst, PlazaId = plazaId, Tipo = TipoMovimientoPlaza.Creacion, Fecha = fecha, Justificacion = "Prueba", Clase = "Profesional",
            Jornada = "Completa", Condicion = Condicion.Propiedad, MontoBase = monto, Estado = EstadoPlaza.Activa, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Periodo mensual (desde/hasta inclusivos) con corte de novedades el 20.</summary>
    public Task<long> Periodo(Entorno e, int anio = 2027, int mes = 3) =>
        Escalar<long>(@"INSERT INTO planilla.periodo_pago (institucion_id, anio, numero, frecuencia, desde, hasta, corte_novedades, fecha_pago,
                      estado, creado_por, creado_en)
                   VALUES (@i, @a, @m, 'Mensual', @ini, @fin, @corte, @pago, 'Abierto', @u, now()) RETURNING id",
            ("i", e.Inst), ("a", anio), ("m", mes), ("ini", new DateOnly(anio, mes, 1)),
            ("fin", new DateOnly(anio, mes, DateTime.DaysInMonth(anio, mes))), ("corte", new DateOnly(anio, mes, 20)),
            ("pago", new DateOnly(anio, mes, DateTime.DaysInMonth(anio, mes))), ("u", e.Calc));

    /// <summary>Periodo que inicia 20 dias antes del corte y termina 5 dias despues (unico periodo de la institucion).</summary>
    public Task<long> PeriodoConCorte(Entorno e, DateOnly corte, int numero, string estado = "Abierto") =>
        Escalar<long>(@"INSERT INTO planilla.periodo_pago (institucion_id, anio, numero, frecuencia, desde, hasta, corte_novedades, fecha_pago,
                      estado, creado_por, creado_en)
                   VALUES (@i, @a, @n, 'Mensual', @ini, @fin, @corte, @fin, @e, @u, now()) RETURNING id",
            ("i", e.Inst), ("a", corte.AddDays(-20).Year), ("n", numero), ("ini", corte.AddDays(-20)), ("fin", corte.AddDays(5)), ("corte", corte),
            ("e", estado), ("u", e.Calc));

    public Task<long> Perfil(Entorno e, long persona, string esquema, string estado = "Aprobado") =>
        estado == "Aprobado"
            ? Escalar<long>(@"INSERT INTO planilla.perfil_pago (institucion_id, persona_id, esquema, respaldo, vigente_desde, estado, propuesto_por, propuesto_en,
                               resuelto_por, resuelto_en)
                             VALUES (@i, @p, @es, 'Acuerdo', @d, 'Aprobado', @u, now(), @r, now()) RETURNING id",
                ("i", e.Inst), ("p", persona), ("es", esquema), ("d", Desde), ("u", e.Calc), ("r", e.Rev))
            : Escalar<long>(@"INSERT INTO planilla.perfil_pago (institucion_id, persona_id, esquema, respaldo, vigente_desde, estado, propuesto_por, propuesto_en)
                             VALUES (@i, @p, @es, 'Acuerdo', @d, 'Propuesto', @u, now()) RETURNING id",
                ("i", e.Inst), ("p", persona), ("es", esquema), ("d", Desde.AddMonths(6)), ("u", e.Calc));

    public Task<long> Cuenta(Entorno e, long persona, string estado = "Aprobado") =>
        estado == "Aprobado"
            ? Escalar<long>(@"INSERT INTO planilla.cuenta_pago (institucion_id, persona_id, iban_cifrado, ultimos4, respaldo, vigente_desde, estado, propuesto_por,
                               propuesto_en, resuelto_por, resuelto_en)
                             VALUES (@i, @p, @c, '4066', 'Certificacion', @d, 'Aprobado', @u, now(), @r, now()) RETURNING id",
                ("i", e.Inst), ("p", persona), ("c", Protector.Cifrar(Iban)), ("d", Desde), ("u", e.Calc), ("r", e.Rev))
            : Escalar<long>(@"INSERT INTO planilla.cuenta_pago (institucion_id, persona_id, iban_cifrado, ultimos4, respaldo, vigente_desde, estado, propuesto_por,
                               propuesto_en)
                             VALUES (@i, @p, @c, '4066', 'Certificacion', @d, 'Propuesto', @u, now()) RETURNING id",
                ("i", e.Inst), ("p", persona), ("c", Protector.Cifrar(Iban)), ("d", Desde.AddMonths(6)), ("u", e.Calc));

    /// <summary>Concepto de pago (con version aprobada si <paramref name="conVersion"/>) y plus ligado. Devuelve (plusId, codigo).</summary>
    public async Task<(long Plus, string Codigo)> Plus(Entorno e, bool conVersion = true, bool permiteGlobal = true)
    {
        var cod = "PL" + Interlocked.Increment(ref _n) + e.Codigo.Replace("-", "_").ToUpperInvariant();
        var concepto = await Escalar<long>(
            "INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, creado_por, creado_en) VALUES (@i, @c, 'x', 'Pago', @u, now()) RETURNING id",
            ("i", e.Inst), ("c", cod), ("u", e.Calc));
        if (conVersion)
            await Ejecutar(@"INSERT INTO planilla.concepto_version (institucion_id, concepto_id, version, cotiza, grava_renta, suma_aguinaldo,
                               suma_salario_escolar, permite_salario_global, tipo_calculo, orden, norma, vigente_desde, estado, propuesto_por, propuesto_en,
                               resuelto_por, resuelto_en)
                             VALUES (@i, @c, 1, true, true, true, true, @g, 'MontoMensual', 1, 'Norma', DATE '2020-01-01', 'Aprobado', @u, now(), @r, now())",
                ("i", e.Inst), ("c", concepto), ("g", permiteGlobal), ("u", e.Calc), ("r", e.Rev));
        var plus = await Escalar<long>(
            @"INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, concepto_id, creado_por, creado_en)
              VALUES (@i, @c, 'Plus', 'Anios', true, @k, @u, now()) RETURNING id",
            ("i", e.Inst), ("c", cod), ("k", concepto), ("u", e.Calc));
        return (plus, cod);
    }

    public Task<long> Componente(Entorno e, long persona, long plus, string estado = "Aprobado") =>
        estado == "Aprobado"
            ? Escalar<long>(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, monto, respaldo, vigente_desde, estado,
                               propuesto_por, propuesto_en, resuelto_por, resuelto_en)
                             VALUES (@i, @p, @pl, 3, @m, 'Acuerdo', @d, 'Aprobado', @u, now(), @r, now()) RETURNING id",
                ("i", e.Inst), ("p", persona), ("pl", plus), ("m", MontoPlus), ("d", Desde), ("u", e.Calc), ("r", e.Rev))
            : Escalar<long>(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, respaldo, vigente_desde, estado,
                               propuesto_por, propuesto_en)
                             VALUES (@i, @p, @pl, 3, 'Acuerdo', @d, 'Propuesto', @u, now()) RETURNING id",
                ("i", e.Inst), ("p", persona), ("pl", plus), ("d", Desde), ("u", e.Calc));

    /// <summary>Novedad sincronizada en Error (origen Nombramiento, sin huella).</summary>
    public Task<long> NovedadError(Entorno e, long persona, DateOnly rige) =>
        Escalar<long>(@"INSERT INTO planilla.novedad_planilla (institucion_id, persona_id, origen, origen_id, version, huella, tipo, fecha_rige, detalle,
                           estado, mensaje, registrado_en)
                         VALUES (@i, @p, 'Nombramiento', @o, 1, '', 'Movimiento', @r, '{}', 'Error', 'fallo de prueba', now()) RETURNING id",
            ("i", e.Inst), ("p", persona), ("o", "E" + Interlocked.Increment(ref _n)), ("r", rige));

    /// <summary>Novedad de carrera recibida (huella valida).</summary>
    public Task<long> NovedadCarrera(Entorno e, long persona, DateOnly rige, string tipo = "CarreraAlta") =>
        Escalar<long>(@"INSERT INTO planilla.novedad_planilla (institucion_id, persona_id, origen, origen_id, version, huella, tipo, fecha_rige, detalle,
                           estado, registrado_en)
                         VALUES (@i, @p, 'Carrera', @o, 1, repeat('a', 64), @t, @r, '{}', 'Recibida', now()) RETURNING id",
            ("i", e.Inst), ("p", persona), ("o", "K" + Interlocked.Increment(ref _n)), ("t", tipo), ("r", rige));

    /// <summary>Novedad manual propuesta (concepto de pago general, con monto).</summary>
    public async Task<long> NovedadManualPropuesta(Entorno e, long persona, DateOnly rige)
    {
        var cod = "NM" + Interlocked.Increment(ref _n) + e.Codigo.Replace("-", "_").ToUpperInvariant();
        var concepto = await Escalar<long>(
            "INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, creado_por, creado_en) VALUES (@i, @c, 'x', 'Pago', @u, now()) RETURNING id",
            ("i", e.Inst), ("c", cod), ("u", e.Calc));
        return await Escalar<long>(@"INSERT INTO planilla.novedad_planilla (institucion_id, persona_id, origen, origen_id, version, huella, tipo, fecha_rige,
                           detalle, concepto_id, monto, estado, registrado_por, registrado_en)
                         VALUES (@i, @p, 'Manual', @o, 1, '', 'PagoManual', @r, '{}', @c, @m, 'Propuesta', @u, now()) RETURNING id",
            ("i", e.Inst), ("p", persona), ("o", cod), ("r", rige), ("c", concepto), ("m", MontoNovedad), ("u", e.Calc));
    }

    public async Task<long> Dependiente(Entorno e, long persona, string identificacion, string nombre = "Hijo Prueba")
    {
        await using var db = e.D.Admin();
        var x = new DependienteFamiliar
        {
            InstitucionId = e.Inst, PersonaId = persona, Nombre = nombre, TipoIdentificacion = "cedula", NumeroIdentificacion = identificacion,
            Parentesco = Parentesco.Hijo, FechaNacimiento = new DateOnly(2018, 5, 1), EsCargaFamiliar = true, TieneDiscapacidad = false, Activo = true,
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.DependientesFamiliares.Add(x);
        await db.SaveChangesAsync();
        return x.Id;
    }

    /// <summary>Credito fiscal por hijo enlazado por la identificacion (normalizada) del dependiente.</summary>
    public Task<long> Credito(Entorno e, long persona, string identificacion, string estado = "Aprobado") =>
        estado == "Aprobado"
            ? Escalar<long>(@"INSERT INTO planilla.credito_fiscal (institucion_id, persona_id, tipo, dependiente_identificacion, respaldo, vigente_desde, estado,
                               propuesto_por, propuesto_en, resuelto_por, resuelto_en)
                             VALUES (@i, @p, 'Hijo', @d, 'Constancia', @desde, 'Aprobado', @u, now(), @r, now()) RETURNING id",
                ("i", e.Inst), ("p", persona), ("d", Normalizar(identificacion)), ("desde", Desde), ("u", e.Calc), ("r", e.Rev))
            : Escalar<long>(@"INSERT INTO planilla.credito_fiscal (institucion_id, persona_id, tipo, dependiente_identificacion, respaldo, vigente_desde, estado,
                               propuesto_por, propuesto_en)
                             VALUES (@i, @p, 'Hijo', @d, 'Constancia', @desde, 'Propuesto', @u, now()) RETURNING id",
                ("i", e.Inst), ("p", persona), ("d", Normalizar(identificacion)), ("desde", Desde), ("u", e.Calc));

    private static string Normalizar(string id) => Gente360.Dominio.Planillas.Insumos.CreditoFiscal.NormalizarIdentificacion(id);

    public async Task<T> Escalar<T>(string sql, params (string, object)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task Ejecutar(string sql, params (string, object)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
        await cmd.ExecuteNonQueryAsync();
    }
}
