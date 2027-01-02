using Gente360.Dominio.Carrera;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Planillas.Conceptos;
using Gente360.Dominio.Planillas.Configuracion;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Planillas.Motor;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas.Motor;
using Gente360.Pruebas.Integracion;
using Gente360.Pruebas.Unidad.Planillas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Inc 35 Task 6: el armador lee la base y construye los insumos del motor puro. Se verifica de punta a punta con el motor y los
/// parametros de referencia; el aislamiento por institucion y que solo lo aprobado entra.
/// </summary>
public class ArmadorInsumosTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private readonly SemillaInsumos _s = new(pg);
    private static readonly DateOnly D0 = new(2027, 3, 1);
    private static readonly DateOnly H0 = new(2027, 3, 31);
    private int _n;

    private async Task<T> Con<T>(long inst, Func<IServiceProvider, Task<T>> uso)
    {
        await using var fabrica = new FabricaApi(pg.CadenaApp);
        using var scope = fabrica.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
        return await uso(scope.ServiceProvider);
    }

    private async Task<PeriodoPago> PeriodoMarzo(SemillaInsumos.Entorno e, string frecuencia = "Mensual", int mes = 3, int dia1 = 1, int dia2 = 31, int numero = 0)
    {
        var id = await _s.Escalar<long>(@"INSERT INTO planilla.periodo_pago (institucion_id, anio, numero, frecuencia, desde, hasta, corte_novedades, fecha_pago,
                      estado, creado_por, creado_en)
                   VALUES (@i, 2027, @n, @f, @a, @b, @c, @b, 'Abierto', @u, now()) RETURNING id",
            ("i", e.Inst), ("n", numero == 0 ? mes : numero), ("f", frecuencia), ("a", new DateOnly(2027, mes, dia1)), ("b", new DateOnly(2027, mes, dia2)),
            ("c", new DateOnly(2027, mes, dia1)), ("u", e.Calc));
        return new PeriodoPago
        {
            Id = id, InstitucionId = e.Inst, Anio = 2027, Numero = mes, Frecuencia = Enum.Parse<FrecuenciaPago>(frecuencia),
            Desde = new DateOnly(2027, mes, dia1), Hasta = new DateOnly(2027, mes, dia2),
        };
    }

    private static PeriodoCalculo Calculo(PeriodoPago p, int numeroEnMes = 1) => new(p.Desde, p.Hasta, p.Frecuencia, numeroEnMes);

    private Task<IReadOnlyList<(long PersonaId, InsumosPersona Insumos)>> Armar(SemillaInsumos.Entorno e, PeriodoPago p) =>
        Con(e.Inst, sp => sp.GetRequiredService<ArmadorInsumosPersona>().ArmarAsync(e.Inst, p, default));

    /// <summary>Concepto de pago con version aprobada vigente desde 2020 (origen opcional).</summary>
    private async Task<long> Concepto(SemillaInsumos.Entorno e, string codigo, string origen = "General", bool cotiza = true, bool renta = true, string? clase = null)
    {
        var id = await _s.Escalar<long>(
            "INSERT INTO planilla.concepto (institucion_id, codigo, nombre, naturaleza, origen, clase_rebajo, creado_por, creado_en) VALUES (@i, @c, @c, @n, @o, @k, @u, now()) RETURNING id",
            ("i", e.Inst), ("c", codigo), ("n", clase is null ? "Pago" : "Rebajo"), ("o", origen), ("k", (object?)clase ?? DBNull.Value), ("u", e.Calc));
        await _s.Ejecutar(@"INSERT INTO planilla.concepto_version (institucion_id, concepto_id, version, cotiza, grava_renta, suma_aguinaldo,
                               suma_salario_escolar, permite_salario_global, tipo_calculo, orden, norma, vigente_desde, estado, propuesto_por, propuesto_en,
                               resuelto_por, resuelto_en)
                             VALUES (@i, @c, 1, @k, @r, true, true, true, 'MontoMensual', 1, 'Norma', DATE '2020-01-01', 'Aprobado', @u, now(), @v, now())",
            ("i", e.Inst), ("c", id), ("k", cotiza), ("r", renta), ("u", e.Calc), ("v", e.Rev));
        return id;
    }

    private async Task Escala(SemillaInsumos.Entorno e, long categoria, decimal monto, string fecha = "2027-01-01")
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using (var c0 = new NpgsqlCommand("SET session_replication_role = replica", cn)) await c0.ExecuteNonQueryAsync();
        long id;
        await using (var q = new NpgsqlCommand("SELECT id FROM planilla.escala_salarial WHERE institucion_id = @i AND estado = 'Aprobada' AND fecha_aplicacion = @f::date", cn))
        {
            q.Parameters.AddWithValue("i", e.Inst); q.Parameters.AddWithValue("f", fecha);
            id = (await q.ExecuteScalarAsync()) is long ex ? ex : 0;
        }
        if (id == 0)
        {
        var u2 = await e.D.Usuario(e.Inst, $"b{Guid.NewGuid():N}@e.test", true);
        var u3 = await e.D.Usuario(e.Inst, $"c{Guid.NewGuid():N}@e.test", true);
        var numero = Interlocked.Increment(ref _n);
        await using var c1 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial
            (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, creada_por, creada_en, enviada_por, enviada_en, resuelta_por, resuelta_en)
            VALUES (@i, @n, 'Aprobada', @f::date, false, @c, now(), @v, now(), @r, now()) RETURNING id", cn);
        c1.Parameters.AddWithValue("i", e.Inst); c1.Parameters.AddWithValue("n", numero); c1.Parameters.AddWithValue("f", fecha);
        c1.Parameters.AddWithValue("c", e.Calc); c1.Parameters.AddWithValue("v", u2); c1.Parameters.AddWithValue("r", u3);
        id = (long)(await c1.ExecuteScalarAsync())!;
        }
        await using var c2 = new NpgsqlCommand(@"INSERT INTO planilla.escala_salarial_linea
            (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, monto_base, monto_global, ajustada_a_mano)
            VALUES (@i, @e, @c, false, 'BaseMasPluses', @b, NULL, false)", cn);
        c2.Parameters.AddWithValue("i", e.Inst); c2.Parameters.AddWithValue("e", id); c2.Parameters.AddWithValue("c", categoria); c2.Parameters.AddWithValue("b", monto);
        await c2.ExecuteNonQueryAsync();
    }

    private async Task<long> PlusConcepto(SemillaInsumos.Entorno e, string tipo, long? concepto)
    {
        var cod = "P" + Interlocked.Increment(ref _n) + e.Codigo.Replace("-", "_").ToUpperInvariant();
        return await _s.Escalar<long>(
            @"INSERT INTO planilla.plus_salarial (institucion_id, codigo, descripcion, tipo, activo, concepto_id, creado_por, creado_en)
              VALUES (@i, @c, 'Plus', @t, true, @k, @u, now()) RETURNING id",
            ("i", e.Inst), ("c", cod), ("t", tipo), ("k", (object?)concepto ?? DBNull.Value), ("u", e.Calc));
    }

    private Task<long> ComponenteConMonto(SemillaInsumos.Entorno e, long persona, long plus, decimal? monto, string estado = "Aprobado") =>
        _s.Escalar<long>(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, monto, respaldo, vigente_desde, estado,
                               propuesto_por, propuesto_en, resuelto_por, resuelto_en)
                             VALUES (@i, @p, @pl, 3, @m, 'Acuerdo', @d, @e, @u, now(), @r, CASE WHEN @e = 'Aprobado' THEN now() ELSE NULL END) RETURNING id",
            ("i", e.Inst), ("p", persona), ("pl", plus), ("m", (object?)monto ?? DBNull.Value), ("d", SemillaInsumos.Desde), ("e", estado), ("u", e.Calc),
            ("r", estado == "Aprobado" ? e.Rev : DBNull.Value));

    private Task AsignarAlPuesto(SemillaInsumos.Entorno e, long plaza, long plus) =>
        _s.Ejecutar(@"INSERT INTO planilla.plus_puesto (institucion_id, plaza_id, plus_id, asignado_en, observacion_asignacion)
                      VALUES (@i, @z, @p, TIMESTAMPTZ '2027-01-01 12:00:00+00', 'Asignado')", ("i", e.Inst), ("z", plaza), ("p", plus));

    private async Task<long> Regla(SemillaInsumos.Entorno e)
    {
        await using var db = e.D.Admin();
        var r = new ReglaCarrera { InstitucionId = e.Inst, Regimen = RegimenCarrera.ServicioCivil, TipoAtestado = "Licenciatura", PuntosPorUnidad = 6, Norma = "N", VigenteDesde = new(2000, 1, 1) };
        db.ReglasCarrera.Add(r);
        await db.SaveChangesAsync();
        return r.Id;
    }

    private async Task Reconocimiento(SemillaInsumos.Entorno e, long persona, decimal puntos, decimal valorPunto, DateOnly rige, DateOnly? ultimo = null, bool conValorPunto = true)
    {
        var regla = await Regla(e);
        await using var db = e.D.Admin();
        if (conValorPunto) db.ValoresPuntoCarrera.Add(new ValorPuntoCarrera { InstitucionId = e.Inst, Monto = valorPunto, Resolucion = "R", VigenteDesde = new(2020, 1, 1) });
        db.Reconocimientos.Add(new ReconocimientoCarrera
        {
            InstitucionId = e.Inst, PersonaId = persona, AtestadoTipo = "GradoAcademico", AtestadoId = Random.Shared.NextInt64(1, 1_000_000), Origen = OrigenReconocimiento.Local,
            Puntos = puntos, Rige = rige, UltimoDiaPago = ultimo, ReglaAplicadaId = regla, ValorPuntoSnapshot = valorPunto, Estado = EstadoReconocimiento.Vigente,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Institucion con concepto base, escala de 800.000 y una persona completa.</summary>
    private async Task<(SemillaInsumos.Entorno E, SemillaInsumos.PersonaSembrada P)> Mundo(string codigo, bool conceptoBase = true)
    {
        var e = await _s.Institucion(codigo);
        if (conceptoBase) await Concepto(e, ArmadorInsumosPersona.CodigoConceptoBase);
        var p = await _s.Persona(e);
        await Escala(e, p.CategoriaId!.Value, 800_000m);
        return (e, p);
    }

    private static ResultadoCalculo Calcular(InsumosPersona i, PeriodoPago p, int numeroEnMes = 1) =>
        MotorPlanilla.Calcular(i, ParametrosReferencia.Crear(), Calculo(p, numeroEnMes));

    [Fact]
    public async Task Arma_doble_pago_de_referencia()
    {
        var (e, p) = await Mundo("arm-ref");
        var anualidad = await Concepto(e, "ANUALIDAD");
        var carrera = await Concepto(e, "CARRERA", "CarreraProfesional");
        Assert.True(carrera > 0);
        var plusAnios = await PlusConcepto(e, "Anios", anualidad);
        await ComponenteConMonto(e, p.Id, plusAnios, 120_000m);
        // Un plus de tipo Puntos asignado al puesto NO genera otra linea: los puntos se pagan solo por carrera.
        var plusPuntos = await PlusConcepto(e, "Puntos", await Concepto(e, "PUNTOS_PLUS"));
        await AsignarAlPuesto(e, p.PlazaId!.Value, plusPuntos);
        await Reconocimiento(e, p.Id, 17m, 2_273m, new DateOnly(2026, 1, 1));
        var per = await PeriodoMarzo(e);

        var r = await Armar(e, per);
        var (id, ins) = Assert.Single(r);
        Assert.Equal(p.Id, id);
        var res = Calcular(ins, per);
        Assert.False(res.ConError, res.CodigoError);
        Assert.Equal(958_641.00m, res.Bruto);
        var linea = Assert.Single(res.Lineas, l => l.Clase == ClaseLinea.Pago && l.Origen == "Carrera");
        Assert.Equal(38_641.00m, linea.Monto);
        Assert.DoesNotContain(res.Lineas, l => l.Descripcion == "PUNTOS_PLUS");
    }

    [Fact]
    public async Task Plus_sin_concepto_no_paga()
    {
        var (e, p) = await Mundo("arm-pluscon");
        var plus = await PlusConcepto(e, "Anios", null);
        await ComponenteConMonto(e, p.Id, plus, 50_000m);
        var per = await PeriodoMarzo(e);

        var (_, ins) = Assert.Single(await Armar(e, per));
        var res = Calcular(ins, per);
        Assert.True(res.ConError);
        Assert.Equal("plus_sin_concepto", res.CodigoError);
    }

    [Fact]
    public async Task Componente_no_reconocido_no_paga()
    {
        var (e, p) = await Mundo("arm-norec");
        var plus = await PlusConcepto(e, "Anios", await Concepto(e, "ANUAL"));
        await AsignarAlPuesto(e, p.PlazaId!.Value, plus);
        var per = await PeriodoMarzo(e);

        var (_, ins) = Assert.Single(await Armar(e, per));
        Assert.Empty(ins.Componentes);
        var res = Calcular(ins, per);
        Assert.False(res.ConError, res.CodigoError);
        Assert.Equal(800_000m, res.Bruto);
        Assert.Single(res.Lineas, l => l.Clase == ClaseLinea.Pago);
    }

    [Fact]
    public async Task Sustituto_y_titular_son_dos_personas()
    {
        var (e, titular) = await Mundo("arm-sust");
        var sustituto = await _s.Persona(e);
        await Escala(e, sustituto.CategoriaId!.Value, 700_000m);
        var per = await PeriodoMarzo(e);

        var r = await Armar(e, per);
        Assert.Equal(2, r.Count);
        Assert.Equal([titular.Id, sustituto.Id], r.Select(x => x.PersonaId).Order().ToArray());
        Assert.Equal(800_000m, Calcular(r.Single(x => x.PersonaId == titular.Id).Insumos, per).Bruto);
        Assert.Equal(700_000m, Calcular(r.Single(x => x.PersonaId == sustituto.Id).Insumos, per).Bruto);
    }

    [Fact]
    public async Task Dos_nombramientos_misma_persona_un_insumo()
    {
        var (e, p) = await Mundo("arm-dos");
        await using (var db = e.D.Admin())
        {
            var plaza2 = new Gente360.Dominio.Plazas.Plaza
            {
                InstitucionId = e.Inst, Numero = "PZ-DOS-" + p.Id, Clase = "Profesional", Jornada = "Completa", Condicion = Condicion.Propiedad,
                Estado = Gente360.Dominio.Plazas.EstadoPlaza.Activa, CategoriaSalarialId = p.CategoriaId, MontoBase = 1m, FechaCreacion = DateTimeOffset.UtcNow,
            };
            db.Plazas.Add(plaza2);
            await db.SaveChangesAsync();
            // La BD no admite dos nombramientos a la vez por persona: el segundo empieza el 16 y el primero termina el 15.
            await db.Database.ExecuteSqlRawAsync("UPDATE nombramiento SET vigencia_hasta = '2027-03-16' WHERE id = {0}", p.NombramientoId);
            db.Nombramientos.Add(new Nombramiento
            {
                InstitucionId = e.Inst, PersonaId = p.Id, Puesto = "Docente", Clase = "Profesional", Jornada = "Completa",
                Condicion = Condicion.Propiedad, PlazaId = plaza2.Id, VigenciaDesde = new DateOnly(2027, 3, 16), FechaCreacion = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var per = await PeriodoMarzo(e);

        var (id, ins) = Assert.Single(await Armar(e, per));
        Assert.Equal(p.Id, id);
        Assert.Equal(2, ins.Nombramientos.Select(t => t.NombramientoId).Distinct().Count());
        Assert.Contains(ins.Nombramientos, t => t.Desde == D0 && t.Hasta == new DateOnly(2027, 3, 15));
        Assert.Contains(ins.Nombramientos, t => t.Desde == new DateOnly(2027, 3, 16) && t.Hasta == H0);
    }

    [Fact]
    public async Task Solo_lo_aprobado()
    {
        var (e, p) = await Mundo("arm-aprob");
        var plus = await PlusConcepto(e, "Anios", await Concepto(e, "ANUAL"));
        await ComponenteConMonto(e, p.Id, plus, 10_000m, "Propuesto");
        await _s.Credito(e, p.Id, "1-2222-3333", "Propuesto");
        await _s.Cuenta(e, p.Id, "Propuesto");
        var rebajo = await Concepto(e, "ASOC", clase: "Voluntario");
        await _s.Ejecutar(@"INSERT INTO planilla.rebajo_persona
            (institucion_id, persona_id, respaldo, vigente_desde, estado, propuesto_por, propuesto_en, concepto_id, forma, monto,
             beneficiario_nombre, beneficiario_identificacion, referencia, recibido_en)
            VALUES (@i, @p, 'oficio', '2027-01-01', 'Propuesto', @u, now(), @c, 'MontoFijo', 5000, 'B', '1-1111-1111', 'R1', '2027-01-01')",
            ("i", e.Inst), ("p", p.Id), ("u", e.Calc), ("c", rebajo));
        var per = await PeriodoMarzo(e);

        var (_, ins) = Assert.Single(await Armar(e, per));
        Assert.Empty(ins.Componentes);
        Assert.Empty(ins.Rebajos);
        Assert.Equal(0, ins.CreditosHijo);
        Assert.True(ins.TieneCuenta); // la aprobada sembrada; la propuesta no suma
    }


    [Fact]
    public async Task Aislamiento_por_institucion()
    {
        var (a, pa) = await Mundo("arm-aisl-a");
        var (b, pb) = await Mundo("arm-aisl-b");
        var perA = await PeriodoMarzo(a);
        await PeriodoMarzo(b);

        var r = await Armar(a, perA);
        var (id, _) = Assert.Single(r);
        Assert.Equal(pa.Id, id);
        Assert.NotEqual(pb.Id, id);
    }

    [Fact]
    public async Task Sin_concepto_base_es_error()
    {
        var (e, _) = await Mundo("arm-sinbase", conceptoBase: false);
        var per = await PeriodoMarzo(e);

        var (_, ins) = Assert.Single(await Armar(e, per));
        var res = Calcular(ins, per);
        Assert.True(res.ConError);
        Assert.Equal("sin_concepto_base", res.CodigoError);
    }

    [Fact]
    public async Task Segunda_quincena_lee_la_primera()
    {
        var (e, p) = await Mundo("arm-q2");
        var q1 = await PeriodoMarzo(e, "Quincenal", 3, 1, 15, 1);
        var q2 = await PeriodoMarzo(e, "Quincenal", 3, 16, 31, 2);

        // Sin corrida de la primera: alerta y se calcula como si fuera igual.
        var (_, sin) = Assert.Single(await Armar(e, q2));
        Assert.True(sin.QuincenaAnteriorSinCalcular);
        Assert.Contains("quincena_anterior_sin_calcular", Calcular(sin, q2, 2).Alertas);

        // Con la corrida Terminada de la primera: base y renta retenida salen de su resultado.
        var corrida = await _s.Escalar<long>(@"INSERT INTO planilla.corrida (institucion_id, periodo_id, estado, total, listas, version_motor, solicitada_por, solicitada_en, iniciada_en, terminada_en)
            VALUES (@i, @p, 'Terminada', 1, 1, '1', @u, now(), now(), now()) RETURNING id", ("i", e.Inst), ("p", q1.Id), ("u", e.Calc));
        var resultado = await _s.Escalar<long>(@"INSERT INTO planilla.resultado_persona (institucion_id, corrida_id, persona_id, nombramiento_ids, insumos, huella, bruto, cargas_persona,
                renta, otras_rebajas, neto, cargas_patronales, con_error, requiere_revision)
            VALUES (@i, @c, @p, '1', '{}', 'h', 400000, 0, 12345.67, 0, 0, 0, false, false) RETURNING id", ("i", e.Inst), ("c", corrida), ("p", p.Id));
        await _s.Ejecutar(@"INSERT INTO planilla.resultado_linea (institucion_id, resultado_id, orden, clase, origen, descripcion, monto, explicacion, cotiza, grava_renta, suma_aguinaldo, suma_salario_escolar)
            VALUES (@i, @r, 1, 'Pago', 'Escala', 'Salario', 400000, 'x', true, true, true, true),
                   (@i, @r, 2, 'Renta', 'Renta', 'Renta', 12345.67, 'x', false, false, false, false)", ("i", e.Inst), ("r", resultado));

        var (_, con) = Assert.Single(await Armar(e, q2));
        Assert.False(con.QuincenaAnteriorSinCalcular);
        Assert.Equal(400_000m, con.BaseRentaQuincenaAnterior);
        Assert.Equal(12_345.67m, con.RentaRetenidaMes);
    }

    [Fact]
    public async Task Nombramiento_de_dos_dias_dentro_del_mes_paga_dos_dias()
    {
        var e = await _s.Institucion("arm-corto");
        await Concepto(e, ArmadorInsumosPersona.CodigoConceptoBase);
        var p = await _s.Persona(e, new SemillaInsumos.Opciones(VigenciaDesde: new DateOnly(2027, 3, 2), VigenciaHasta: new DateOnly(2027, 3, 4)));
        await Escala(e, p.CategoriaId!.Value, 800_000m);
        var per = await PeriodoMarzo(e);

        var (id, ins) = Assert.Single(await Armar(e, per));
        Assert.Equal(p.Id, id);
        var res = Calcular(ins, per);
        Assert.False(res.ConError, res.CodigoError);
        Assert.Equal(53_333.33m, res.Bruto); // 800.000 x 2 / 30
    }

    [Fact]
    public async Task Carrera_sin_valor_punto_vigente_es_error()
    {
        var (e, p) = await Mundo("arm-sinvp");
        await Concepto(e, "CARRERA", "CarreraProfesional");
        await Reconocimiento(e, p.Id, 17m, 2_273m, new DateOnly(2026, 1, 1), conValorPunto: false);
        var per = await PeriodoMarzo(e);

        var (_, ins) = Assert.Single(await Armar(e, per));
        Assert.Empty(ins.Carrera);
        var res = Calcular(ins, per);
        Assert.True(res.ConError);
        Assert.Equal("sin_valor_punto_carrera", res.CodigoError);
    }

    [Fact]
    public async Task Dos_conceptos_de_carrera_vigentes_es_error()
    {
        var (e, p) = await Mundo("arm-ambig");
        await Concepto(e, "CARRERA1", "CarreraProfesional");
        // La BD admite uno solo por institucion; se suelta el indice unico solo en esta base de pruebas para simular configuracion danada.
        await _s.Ejecutar("DROP INDEX IF EXISTS planilla.ux_concepto_origen_reservado");
        await Concepto(e, "CARRERA2", "CarreraProfesional");
        await Reconocimiento(e, p.Id, 17m, 2_273m, new DateOnly(2026, 1, 1));
        var per = await PeriodoMarzo(e);

        var (_, ins) = Assert.Single(await Armar(e, per));
        Assert.Equal("concepto_carrera_ambiguo", Calcular(ins, per).CodigoError);
    }

    [Fact]
    public async Task Escala_nueva_a_mitad_de_mes_parte_el_tramo()
    {
        var (e, p) = await Mundo("arm-cortes-esc");
        await Escala(e, p.CategoriaId!.Value, 900_000m, "2027-03-16");
        var per = await PeriodoMarzo(e);

        var (_, ins) = Assert.Single(await Armar(e, per));
        Assert.Equal([800_000m, 900_000m], ins.Nombramientos.OrderBy(t => t.Desde).Select(t => t.BaseMensual!.Value).ToArray());
        Assert.Equal(850_000m, Calcular(ins, per).Bruto); // 800.000 x 15/30 + 900.000 x 15/30
    }

    [Fact]
    public async Task Valor_nuevo_del_plus_del_puesto_a_mitad_de_mes_parte_el_componente()
    {
        var (e, p) = await Mundo("arm-cortes-plus");
        var plus = await PlusConcepto(e, "Cantidad", await Concepto(e, "PLUS_PUESTO"));
        var col = await _s.Escalar<long>(@"INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden)
            VALUES (@i, @p, 'Monto', 'Monetario', 1) RETURNING id", ("i", e.Inst), ("p", plus));
        await AsignarAlPuesto(e, p.PlazaId!.Value, plus);
        var asig = await _s.Escalar<long>("SELECT id FROM planilla.plus_puesto WHERE institucion_id = @i AND plus_id = @p", ("i", e.Inst), ("p", plus));
        await _s.Ejecutar(@"INSERT INTO planilla.valor_plus_puesto (institucion_id, plus_puesto_id, columna_id, valor_numero, vigente_desde, vigente_hasta, registrado_por, registrado_en, cerrado_por, cerrado_en)
            VALUES (@i, @a, @c, 10000, '2027-01-01', '2027-03-16', @u, now(), @u, now())", ("i", e.Inst), ("a", asig), ("c", col), ("u", e.Calc));
        await _s.Ejecutar(@"INSERT INTO planilla.valor_plus_puesto (institucion_id, plus_puesto_id, columna_id, valor_numero, vigente_desde, registrado_por, registrado_en)
            VALUES (@i, @a, @c, 20000, '2027-03-16', @u, now())", ("i", e.Inst), ("a", asig), ("c", col), ("u", e.Calc));
        await ComponenteConMonto(e, p.Id, plus, null);
        var per = await PeriodoMarzo(e);

        var (_, ins) = Assert.Single(await Armar(e, per));
        Assert.Equal([10_000m, 20_000m], ins.Componentes.OrderBy(c => c.Desde).Select(c => c.MontoMensual!.Value).ToArray());
        var res = Calcular(ins, per);
        Assert.False(res.ConError, res.CodigoError);
        Assert.Equal(815_000m, res.Bruto); // 800.000 + 10.000 x 15/30 + 20.000 x 15/30
    }

    [Fact]
    public async Task Rebajo_que_inicia_a_mitad_de_mes_se_recorta_al_periodo()
    {
        var (e, p) = await Mundo("arm-cortes-reb");
        var asoc = await Concepto(e, "ASOC", clase: "Voluntario");
        await _s.Ejecutar(@"INSERT INTO planilla.rebajo_persona
            (institucion_id, persona_id, respaldo, vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en, concepto_id, forma, monto,
             beneficiario_nombre, beneficiario_identificacion, referencia, recibido_en)
            VALUES (@i, @p, 'oficio', '2027-03-16', 'Aprobado', @u, now(), @r, now(), @c, 'MontoFijo', 30000, 'B', '1-1111-1111', 'R1', '2027-03-10')",
            ("i", e.Inst), ("p", p.Id), ("u", e.Calc), ("r", e.Rev), ("c", asoc));
        var per = await PeriodoMarzo(e);

        var (_, ins) = Assert.Single(await Armar(e, per));
        var r = Assert.Single(ins.Rebajos);
        Assert.Equal((new DateOnly(2027, 3, 16), H0), (r.Desde, r.Hasta));
        Assert.Equal(ClaseRebajo.Voluntario, r.Clase);
    }


    [Fact]
    public async Task Segunda_quincena_con_primera_en_error_se_distingue_de_sin_calcular()
    {
        var (e, p) = await Mundo("arm-q2err");
        var q1 = await PeriodoMarzo(e, "Quincenal", 3, 1, 15, 1);
        var q2 = await PeriodoMarzo(e, "Quincenal", 3, 16, 31, 2);
        var corrida = await _s.Escalar<long>(@"INSERT INTO planilla.corrida (institucion_id, periodo_id, estado, total, listas, version_motor, solicitada_por, solicitada_en, iniciada_en, terminada_en)
            VALUES (@i, @p, 'Terminada', 1, 1, '1', @u, now(), now(), now()) RETURNING id", ("i", e.Inst), ("p", q1.Id), ("u", e.Calc));
        await _s.Ejecutar(@"INSERT INTO planilla.resultado_persona (institucion_id, corrida_id, persona_id, nombramiento_ids, insumos, huella, bruto, cargas_persona,
                renta, otras_rebajas, neto, cargas_patronales, con_error, codigo_error, requiere_revision)
            VALUES (@i, @c, @p, '1', '{}', 'h', 0, 0, 0, 0, 0, 0, true, 'sin_escala', false)", ("i", e.Inst), ("c", corrida), ("p", p.Id));

        var (_, ins) = Assert.Single(await Armar(e, q2));
        Assert.False(ins.QuincenaAnteriorSinCalcular);
        Assert.True(ins.QuincenaAnteriorConError);
        var alertas = Calcular(ins, q2, 2).Alertas;
        Assert.Contains("quincena_anterior_con_error", alertas);
        Assert.DoesNotContain("quincena_anterior_sin_calcular", alertas);
    }
}
