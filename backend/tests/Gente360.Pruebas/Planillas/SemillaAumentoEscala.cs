using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Dominio.Plazas;
using Gente360.Infraestructura.Persistencia;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gente360.Pruebas.Planillas;

/// <summary>
/// Montaje compartido del Inc 38 (T5–T10): el escenario del §10 del diseño. Institucion con planillas; categoria C
/// (BaseMasPluses, no profesional) y categoria D; escala 1 aprobada en <see cref="A1"/> (C: base 800000, global 1000000) y
/// escala 2 en <see cref="A2"/> con 5 % y aplica salario global (C: base 840000, global 1050000). Las escalas se siembran por
/// SQL con el rol de la app respetando Borrador -> PorAprobar -> Aprobada (tres usuarios distintos), sin apagar triggers.
/// Cuatro personas nombradas desde 2020 (una plaza de C cada una): tres en Compuesto con pluses fijos de 100000,
/// 200000 + 20000 y 300000, y una en Global. Tipos de accion activos de las dos clases salariales con una cadena de dos
/// pasos (Jefa, Rh). Uso: <c>await using var s = new SemillaAumentoEscala(pg); var m = await s.Crear();</c>
/// </summary>
public sealed class SemillaAumentoEscala(PostgresFixture pg) : IAsyncDisposable
{
    /// <summary>Fecha de aplicacion de la escala 1 (inicial).</summary>
    public static readonly DateOnly A1 = new(2027, 1, 1);

    /// <summary>Fecha de aplicacion de la escala 2.</summary>
    public static readonly DateOnly A2 = new(2027, 7, 1);

    /// <summary>Inicio de los nombramientos de las cuatro personas del §10 (personal actual: anterior a A1).</summary>
    public static readonly DateOnly Ingreso = new(2020, 1, 1);

    public const decimal BaseC1 = 800000m;
    public const decimal GlobalC1 = 1000000m;
    public const decimal BaseC2 = 840000m;
    public const decimal GlobalC2 = 1050000m;
    public const decimal BaseD1 = 900000m;
    public const decimal BaseD2 = 945000m;
    public const decimal PorcentajeEscala2 = 5m;

    public const decimal PlusPersona1 = 100000m;
    /// <summary>Plus de la persona 2 cuyo concepto NO permite salario global (se cierra al trasladarse a Global).</summary>
    public const decimal PlusPersona2SinGlobal = 200000m;
    /// <summary>Plus de la persona 2 cuyo concepto SI permite salario global (sigue abierto al trasladarse).</summary>
    public const decimal PlusPersona2ConGlobal = 20000m;
    public const decimal PlusPersona3 = 300000m;

    /// <summary>Persona sembrada: nombramiento vigente, su plaza, su cedula y el perfil de pago aprobado (null si no tiene).</summary>
    public sealed record PersonaEscala(long Id, long NombramientoId, long? PlazaId, string Cedula, EsquemaSalarial? Esquema, long? PerfilId,
        IReadOnlyList<Componente> Componentes);

    /// <summary>Componente reconocido sembrado (id de componente_persona, plus, monto fijo).</summary>
    public sealed record Componente(long Id, long PlusId, decimal Monto);

    /// <summary>Aprobador de la cadena: persona (con cedula) y su usuario ligado.</summary>
    public sealed record Aprobador(long PersonaId, long UsuarioId, string Cedula);

    /// <summary>
    /// Escenario sembrado. <c>Calc</c> (planilla.ver + calcular), <c>Rev</c> (planilla.ver + revisar) y <c>Ver</c> (planilla.ver)
    /// salen de <see cref="SemillaInsumos.Institucion"/>; <c>Admin</c> es administrador sin permisos planilla.*.
    /// Escalas: creada por <c>EscalaCreadaPor</c>, enviada por <c>Calc</c> y resuelta por <c>Rev</c>.
    /// </summary>
    public sealed record Mundo(SemillaInsumos.Entorno Entorno, long Inst, string Codigo,
        long CategoriaC, long CategoriaD, long Escala1, long Escala2, bool Escala2Aprobada,
        PersonaEscala P1, PersonaEscala P2, PersonaEscala P3, PersonaEscala P4,
        long TipoAprobacion, long TipoAumento, long TipoActualizacion, Aprobador Jefa, Aprobador Rh,
        long Calc, long Rev, long Ver, long Admin, long EscalaCreadaPor,
        long ConceptoSinGlobal, long ConceptoConGlobal)
    {
        public DatosTenant D => Entorno.D;
        public IReadOnlyList<PersonaEscala> Personas => [P1, P2, P3, P4];
    }

    /// <summary>Fila de salario reconocido para <see cref="Reconocido"/> (montos como los exige el CHECK del Inc 38).</summary>
    public sealed record FilaReconocida(long AccionId, long PersonaId, long NombramientoId, long CategoriaId, long EscalaId,
        ResultadoAumento Resultado, EsquemaSalarial EsquemaAnterior, EsquemaSalarial EsquemaNuevo, decimal MontoAnterior, decimal MontoNuevo,
        DateOnly RigeDesde, decimal? CompuestoAnterior = null, decimal? CompuestoProyectado = null, decimal? MontoGlobalCategoria = null);

    private int _n;
    private WebApplicationFactory<Program>? _fabrica;

    /// <summary>Siembra de insumos subyacente (perfiles, pluses, periodos, cuentas...).</summary>
    public SemillaInsumos Insumos { get; } = new(pg);

    /// <summary>Crea el escenario completo. Con <paramref name="escala2Aprobada"/> = false la escala 2 queda PorAprobar (enviada por Calc).</summary>
    public async Task<Mundo> Crear(bool escala2Aprobada = true, string? codigo = null)
    {
        codigo ??= "ae-" + Guid.NewGuid().ToString("N")[..8];
        var e = await Insumos.Institucion(codigo);
        var d = e.D;
        var admin = await d.Usuario(e.Inst, $"admin@{codigo}.test", admin: true);
        var creadora = await d.Usuario(e.Inst, $"escala@{codigo}.test");

        long catC, catD;
        await using (var db = d.Admin())
        {
            var c = new CategoriaSalarial
            {
                InstitucionId = e.Inst, CodigoCategoria = "C-" + codigo, Tipo = TipoCategoriaSalarial.BaseMasPluses, SalarioBase = BaseC1,
                MontoGlobal = GlobalC1, VigenteDesde = Ingreso, Profesional = false, Activo = true,
            };
            var dd = new CategoriaSalarial
            {
                InstitucionId = e.Inst, CodigoCategoria = "D-" + codigo, Tipo = TipoCategoriaSalarial.BaseMasPluses, SalarioBase = BaseD1,
                VigenteDesde = Ingreso, Profesional = false, Activo = true,
            };
            db.CategoriasSalariales.AddRange(c, dd);
            await db.SaveChangesAsync();
            (catC, catD) = (c.Id, dd.Id);
        }

        var escala1 = await Escala(e.Inst, 1, A1, false, null, creadora, e.Calc, e.Rev, aprobar: true,
            (catC, null, null, BaseC1, GlobalC1), (catD, null, null, BaseD1, null));
        var escala2 = await Escala(e.Inst, 2, A2, true, escala1, creadora, e.Calc, e.Rev, aprobar: escala2Aprobada,
            (catC, BaseC1, GlobalC1, BaseC2, GlobalC2), (catD, BaseD1, null, BaseD2, null));

        // Pluses: un concepto que no permite salario global (el de 200000) y otro que si (los demas).
        var plusSinGlobal = await Insumos.Plus(e, conVersion: true, permiteGlobal: false);
        var plusConGlobal = await Insumos.Plus(e, conVersion: true, permiteGlobal: true);
        var plus1 = await Insumos.Plus(e, conVersion: true, permiteGlobal: true);
        var plus3 = await Insumos.Plus(e, conVersion: true, permiteGlobal: true);
        var conceptoSin = await Insumos.Escalar<long>("SELECT concepto_id FROM planilla.plus_salarial WHERE id = @p", ("p", plusSinGlobal.Plus));
        var conceptoCon = await Insumos.Escalar<long>("SELECT concepto_id FROM planilla.plus_salarial WHERE id = @p", ("p", plusConGlobal.Plus));

        var m0 = new Mundo(e, e.Inst, codigo, catC, catD, escala1, escala2, escala2Aprobada, null!, null!, null!, null!,
            0, 0, 0, null!, null!, e.Calc, e.Rev, e.Ver, admin, creadora, conceptoSin, conceptoCon);

        var p1 = await ConComponentes(m0, await Persona(m0, Ingreso, await Plaza(m0, catC), EsquemaSalarial.Compuesto), (plus1.Plus, PlusPersona1));
        var p2 = await ConComponentes(m0, await Persona(m0, Ingreso, await Plaza(m0, catC), EsquemaSalarial.Compuesto),
            (plusSinGlobal.Plus, PlusPersona2SinGlobal), (plusConGlobal.Plus, PlusPersona2ConGlobal));
        var p3 = await ConComponentes(m0, await Persona(m0, Ingreso, await Plaza(m0, catC), EsquemaSalarial.Compuesto), (plus3.Plus, PlusPersona3));
        var p4 = await Persona(m0, Ingreso, await Plaza(m0, catC), EsquemaSalarial.Global);

        // Cadena de dos pasos (Jefa, Rh) y tipos de accion activos de las dos clases salariales.
        var jefa = await AprobadorNuevo(m0, "jefa");
        var rh = await AprobadorNuevo(m0, "rh");
        long tipoAprob, tipoAumento, tipoActualizacion;
        await using (var db = d.Admin())
        {
            var aprob = new TipoAprobacion { InstitucionId = e.Inst, Nombre = "Cadena escala " + codigo };
            db.TiposAprobacion.Add(aprob);
            await db.SaveChangesAsync();
            db.PasosAprobacionTipo.AddRange(
                new PasoAprobacionTipo { InstitucionId = e.Inst, TipoAprobacionId = aprob.Id, Orden = 1, AprobadorPersonaId = jefa.PersonaId },
                new PasoAprobacionTipo { InstitucionId = e.Inst, TipoAprobacionId = aprob.Id, Orden = 2, AprobadorPersonaId = rh.PersonaId });
            var aum = new TipoAccionPersonal
            {
                InstitucionId = e.Inst, Nombre = "Aumento por escala", Codigo = "AE-" + codigo, Clase = ClaseMovimiento.AumentoEscala,
                TipoAprobacionId = aprob.Id, Activo = true,
            };
            var act = new TipoAccionPersonal
            {
                InstitucionId = e.Inst, Nombre = "Actualizacion de informacion", Codigo = "AI-" + codigo,
                Clase = ClaseMovimiento.ActualizacionInformacion, TipoAprobacionId = aprob.Id, Activo = true,
            };
            db.TiposAccionPersonal.AddRange(aum, act);
            await db.SaveChangesAsync();
            (tipoAprob, tipoAumento, tipoActualizacion) = (aprob.Id, aum.Id, act.Id);
        }

        return m0 with
        {
            P1 = p1, P2 = p2, P3 = p3, P4 = p4, TipoAprobacion = tipoAprob, TipoAumento = tipoAumento, TipoActualizacion = tipoActualizacion,
            Jefa = jefa, Rh = rh,
        };
    }

    /// <summary>Plaza activa (propiedad) de la categoria dada (null = plaza sin categoria).</summary>
    public async Task<long> Plaza(Mundo m, long? categoriaId)
    {
        var n = Interlocked.Increment(ref _n);
        await using var db = m.D.Admin();
        var p = new Plaza
        {
            InstitucionId = m.Inst, Numero = $"PZ-{m.Codigo}-{n}", Clase = "Profesional", Jornada = "Completa", Condicion = Condicion.Propiedad,
            Estado = EstadoPlaza.Activa, CategoriaSalarialId = categoriaId, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Plazas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>
    /// Persona nueva con un nombramiento abierto desde <paramref name="desde"/> en la plaza dada (null = sin plaza) y, si se da
    /// <paramref name="esquema"/>, perfil de pago aprobado desde <see cref="A1"/> (propuesto por Calc, resuelto por Rev).
    /// </summary>
    public async Task<PersonaEscala> Persona(Mundo m, DateOnly desde, long? plazaId, EsquemaSalarial? esquema = EsquemaSalarial.Compuesto)
    {
        var cedula = Cedula();
        var personaId = await PersonaSola(m, cedula, "Persona");
        var nombramiento = await Nombrar(m, personaId, plazaId, desde);
        long? perfil = esquema is { } es ? await Insumos.Perfil(m.Entorno, personaId, es.ToString()) : null;
        return new PersonaEscala(personaId, nombramiento, plazaId, cedula, esquema, perfil, []);
    }

    /// <summary>Nombramiento (Propiedad) de la persona en la plaza dada, en [desde, hasta).</summary>
    public async Task<long> Nombrar(Mundo m, long personaId, long? plazaId, DateOnly desde, DateOnly? hasta = null)
    {
        await using var db = m.D.Admin();
        var n = new Nombramiento
        {
            InstitucionId = m.Inst, PersonaId = personaId, Puesto = "Analista", Clase = "Profesional", Jornada = "Completa",
            Condicion = Condicion.Propiedad, PlazaId = plazaId, VigenciaDesde = desde, VigenciaHasta = hasta, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Nombramientos.Add(n);
        await db.SaveChangesAsync();
        return n.Id;
    }

    /// <summary>Cierra un nombramiento (fin exclusivo).</summary>
    public async Task Cerrar(Mundo m, long nombramientoId, DateOnly hasta)
    {
        await using var db = m.D.Admin();
        var n = await db.Nombramientos.SingleAsync(x => x.Id == nombramientoId);
        n.VigenciaHasta = hasta;
        await db.SaveChangesAsync();
    }

    /// <summary>Traslado contiguo: cierra el nombramiento en <paramref name="desde"/> y abre otro en la plaza dada desde esa fecha.</summary>
    public async Task<long> Trasladar(Mundo m, long personaId, long nombramientoId, long plazaId, DateOnly desde)
    {
        await Cerrar(m, nombramientoId, desde);
        return await Nombrar(m, personaId, plazaId, desde);
    }

    /// <summary>Solicitud de accion de personal de la persona (por defecto: aumento por escala 2, PendienteEnviar, solicitada por Calc).</summary>
    public async Task<long> Accion(Mundo m, long personaId, ClaseMovimiento clase = ClaseMovimiento.AumentoEscala, int escalaNumero = 2,
        EstadoSolicitudAccion estado = EstadoSolicitudAccion.PendienteEnviar)
    {
        await using var db = m.D.Admin();
        var s = new SolicitudAccionPersonal
        {
            InstitucionId = m.Inst, PersonaId = personaId,
            TipoAccionPersonalId = clase == ClaseMovimiento.ActualizacionInformacion ? m.TipoActualizacion : m.TipoAumento,
            Puesto = "Analista", Clase = "Profesional", Jornada = "Completa", Condicion = Condicion.Propiedad,
            FechaEfectiva = escalaNumero == 1 ? A1 : A2, Estado = estado, SolicitadoPor = m.Calc, FechaCreacion = DateTimeOffset.UtcNow,
            EscalaNumero = escalaNumero,
        };
        db.SolicitudesAccionPersonal.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    /// <summary>Inserta una fila viva de planilla.salario_reconocido con el rol de la app (generada por Calc). Devuelve su id.</summary>
    public Task<long> Reconocido(Mundo m, FilaReconocida f) =>
        App<long>(m.Inst, @"INSERT INTO planilla.salario_reconocido
            (institucion_id, accion_id, persona_id, categoria_salarial_id, nombramiento_id, escala_id, resultado, esquema_anterior, esquema_nuevo,
             monto_anterior, monto_nuevo, compuesto_anterior, compuesto_proyectado, monto_global_categoria, rige_desde, generado_por, generado_en)
            VALUES (@i, @acc, @per, @cat, @nom, @esc, @res, @ea, @en, @ma, @mn, @ca, @cp, @mg, @rige, @u, now()) RETURNING id",
            ("i", m.Inst), ("acc", f.AccionId), ("per", f.PersonaId), ("cat", f.CategoriaId), ("nom", f.NombramientoId), ("esc", f.EscalaId),
            ("res", f.Resultado.ToString()), ("ea", f.EsquemaAnterior.ToString()), ("en", f.EsquemaNuevo.ToString()),
            ("ma", f.MontoAnterior), ("mn", f.MontoNuevo), ("ca", f.CompuestoAnterior), ("cp", f.CompuestoProyectado),
            ("mg", f.MontoGlobalCategoria), ("rige", f.RigeDesde), ("u", m.Calc));

    /// <summary>
    /// Atajo: accion de aumento por escala 2 + fila <c>Aumento</c> Compuesto 800000 -> 840000 en C, rige <see cref="A2"/>, para la
    /// persona dada. Devuelve (accion, fila).
    /// </summary>
    public async Task<(long Accion, long Fila)> AumentoC(Mundo m, PersonaEscala p)
    {
        var accion = await Accion(m, p.Id);
        var fila = await Reconocido(m, new FilaReconocida(accion, p.Id, p.NombramientoId, m.CategoriaC, m.Escala2, ResultadoAumento.Aumento,
            EsquemaSalarial.Compuesto, EsquemaSalarial.Compuesto, BaseC1, BaseC2, A2));
        return (accion, fila);
    }

    /// <summary>Aplica una fila viva (aplicado_en = now(); aplicado_por nulo = sistema).</summary>
    public Task Aplicar(Mundo m, long filaId, long? aplicadoPor = null) =>
        App<object?>(m.Inst, "UPDATE planilla.salario_reconocido SET aplicado_en = now(), aplicado_por = @u WHERE id = @id",
            ("id", filaId), ("u", aplicadoPor));

    /// <summary>Anula una fila viva (anulado_en = now()).</summary>
    public Task Anular(Mundo m, long filaId) =>
        App<object?>(m.Inst, "UPDATE planilla.salario_reconocido SET anulado_en = now() WHERE id = @id", ("id", filaId));

    /// <summary>
    /// Escala adicional (T6) por la secuencia legal: creada por <c>EscalaCreadaPor</c>, enviada por <c>Calc</c> y, si
    /// <paramref name="aprobar"/>, resuelta por <c>Rev</c>. Linea = (categoria, base anterior, global anterior, base, global).
    /// </summary>
    public Task<long> EscalaNueva(Mundo m, int numero, DateOnly fecha, bool aplicaGlobal, long? baseId, bool aprobar,
        params (long Cat, decimal? BaseAnt, decimal? GlobalAnt, decimal? Base, decimal? Global)[] lineas) =>
        Escala(m.Inst, numero, fecha, aplicaGlobal, baseId, m.EscalaCreadaPor, m.Calc, m.Rev, aprobar, lineas);

    /// <summary>
    /// Plus porcentual en la plaza (T6): plus con una columna MontoOPorcentaje asignado a la plaza con valor
    /// <paramref name="porcentaje"/> % desde <see cref="A1"/>, y reconocido a la persona sin monto fijo (cantidad 1, aprobado desde A1).
    /// Devuelve el id del plus.
    /// </summary>
    public async Task<long> PlusPorcentualEnPlaza(Mundo m, long personaId, long plazaId, decimal porcentaje)
    {
        var (plus, _) = await Insumos.Plus(m.Entorno, conVersion: true, permiteGlobal: true);
        var columna = await Insumos.Escalar<long>(@"INSERT INTO planilla.columna_estructura_plus (institucion_id, plus_id, nombre, tipo_dato, orden)
                VALUES (@i, @p, 'Porcentaje', 'MontoOPorcentaje', 1) RETURNING id", ("i", m.Inst), ("p", plus));
        var asignacion = await Insumos.Escalar<long>(@"INSERT INTO planilla.plus_puesto (institucion_id, plaza_id, plus_id, asignado_en, observacion_asignacion)
                VALUES (@i, @z, @p, now() - interval '30 days', 'Resolucion') RETURNING id", ("i", m.Inst), ("z", plazaId), ("p", plus));
        await Insumos.Ejecutar(@"INSERT INTO planilla.valor_plus_puesto (institucion_id, plus_puesto_id, columna_id, modo, valor_numero, vigente_desde,
                registrado_por, registrado_en)
            VALUES (@i, @a, @c, 'Porcentaje', @n, @d, @u, now())", ("i", m.Inst), ("a", asignacion), ("c", columna), ("n", porcentaje), ("d", A1),
            ("u", m.Calc));
        await Insumos.Ejecutar(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, monto, respaldo,
                vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
            VALUES (@i, @p, @pl, 1, NULL, 'Acuerdo', @d, 'Aprobado', @u, now(), @r, now())",
            ("i", m.Inst), ("p", personaId), ("pl", plus), ("d", A1), ("u", m.Calc), ("r", m.Rev));
        return plus;
    }

    /// <summary>Valor del punto de carrera profesional de la institucion, vigente desde 2000 (T6).</summary>
    public async Task ValorPunto(Mundo m, decimal monto)
    {
        await using var db = m.D.Admin();
        db.ValoresPuntoCarrera.Add(new Gente360.Dominio.Carrera.ValorPuntoCarrera
        {
            InstitucionId = m.Inst, Monto = monto, Resolucion = "R", VigenteDesde = new DateOnly(2000, 1, 1),
        });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Novedad de carrera recibida en planilla (T6) con el detalle que arma <c>SincronizadorNovedadesPlanilla</c>:
    /// <c>tipo</c> (Alta/Baja/Cambio), <c>puntos</c> y <c>proporcion</c> como texto, <c>fechaEfectiva</c> y <c>reconocimientoId</c>.
    /// </summary>
    public Task<long> Carrera(Mundo m, long personaId, DateOnly rige, string tipo, decimal puntos, decimal proporcion, long? reconocimientoId)
    {
        var detalle = System.Text.Json.JsonSerializer.Serialize(new
        {
            tipo, puntos = puntos.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
            proporcion = proporcion.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture), fechaEfectiva = rige, reconocimientoId,
        });
        var tipoPlanilla = tipo switch { "Alta" => "CarreraAlta", "Baja" => "CarreraBaja", _ => "CarreraCambio" };
        return Insumos.Escalar<long>(@"INSERT INTO planilla.novedad_planilla (institucion_id, persona_id, origen, origen_id, version, huella, tipo, fecha_rige,
                detalle, estado, registrado_en)
            VALUES (@i, @p, 'Carrera', @o, 1, repeat('b', 64), @t, @r, @d::jsonb, 'Recibida', now()) RETURNING id",
            ("i", m.Inst), ("p", personaId), ("o", "KC" + Interlocked.Increment(ref _n)), ("t", tipoPlanilla), ("r", rige), ("d", detalle));
    }

    /// <summary>
    /// Resuelve <typeparamref name="TServ"/> de un alcance de la API con la institucion fijada por
    /// <see cref="ContextoInstitucionPeticion.Establecer"/> (sin HttpContext), como el callback o un worker.
    /// Usa la fabrica dada o una <see cref="FabricaApi"/> propia (perezosa, se libera con la semilla).
    /// </summary>
    public async Task<R> EnAlcance<TServ, R>(long inst, Func<TServ, Task<R>> uso, WebApplicationFactory<Program>? fabrica = null)
        where TServ : notnull
    {
        fabrica ??= _fabrica ??= new FabricaApi(pg.CadenaApp);
        await using var scope = fabrica.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
        return await uso(scope.ServiceProvider.GetRequiredService<TServ>());
    }

    /// <summary>Ejecuta SQL con el rol de la app y la institucion fijada (RLS activa). Devuelve el escalar (default si no hay).</summary>
    public async Task<T> App<T>(long inst, string sql, params (string, object?)[] ps)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaApp);
        await cn.OpenAsync();
        await using (var set = new NpgsqlCommand("SELECT set_config('app.institucion_id', @v, false)", cn))
        {
            set.Parameters.AddWithValue("v", inst.ToString());
            await set.ExecuteNonQueryAsync();
        }
        await using var cmd = new NpgsqlCommand(sql, cn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        var r = await cmd.ExecuteScalarAsync();
        return r is null or DBNull ? default! : (T)r;
    }

    public async ValueTask DisposeAsync()
    {
        if (_fabrica is not null) await _fabrica.DisposeAsync();
    }

    private string Cedula() => "1" + Random.Shared.Next(10000000, 99999999).ToString() + Interlocked.Increment(ref _n);

    private async Task<long> PersonaSola(Mundo m, string cedula, string nombre)
    {
        await using var db = m.D.Admin();
        var p = new Persona
        {
            InstitucionId = m.Inst, TipoIdentificacion = TipoIdentificacion.Cedula, NumeroIdentificacion = cedula, Nombre = nombre,
            PrimerApellido = "Escala", Estado = EstadoPersona.Activo, FechaIngreso = Ingreso, FechaBaseAntiguedad = Ingreso,
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private async Task<Aprobador> AprobadorNuevo(Mundo m, string rol)
    {
        var cedula = Cedula();
        var persona = await PersonaSola(m, cedula, rol == "jefa" ? "Jefa" : "Rh");
        var usuario = await m.D.UsuarioPoblacion(m.Inst, $"{rol}@{m.Codigo}.test", persona);
        return new Aprobador(persona, usuario, cedula);
    }

    /// <summary>Componentes aprobados desde A1 con monto fijo (cantidad 1; propuestos por Calc, resueltos por Rev).</summary>
    private async Task<PersonaEscala> ConComponentes(Mundo m, PersonaEscala p, params (long Plus, decimal Monto)[] pluses)
    {
        var lista = new List<Componente>();
        foreach (var (plus, monto) in pluses)
        {
            var id = await Insumos.Escalar<long>(@"INSERT INTO planilla.componente_persona (institucion_id, persona_id, plus_id, cantidad, monto, respaldo,
                    vigente_desde, estado, propuesto_por, propuesto_en, resuelto_por, resuelto_en)
                VALUES (@i, @p, @pl, 1, @m, 'Acuerdo', @d, 'Aprobado', @u, now(), @r, now()) RETURNING id",
                ("i", m.Inst), ("p", p.Id), ("pl", plus), ("m", monto), ("d", A1), ("u", m.Calc), ("r", m.Rev));
            lista.Add(new Componente(id, plus, monto));
        }
        return p with { Componentes = lista };
    }

    /// <summary>
    /// Escala por la secuencia legal (rol de la app): INSERT en Borrador con sus lineas, UPDATE a PorAprobar (enviada) y, si
    /// <paramref name="aprobar"/>, UPDATE a Aprobada (resuelta). Linea = (categoria, base anterior, global anterior, base, global).
    /// </summary>
    private async Task<long> Escala(long inst, int numero, DateOnly fecha, bool aplicaGlobal, long? baseId, long creada, long enviada, long resuelta,
        bool aprobar, params (long Cat, decimal? BaseAnt, decimal? GlobalAnt, decimal? Base, decimal? Global)[] lineas)
    {
        var conAumento = baseId is not null;
        var id = await App<long>(inst, @"INSERT INTO planilla.escala_salarial
                (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, tipo_aumento_profesional, valor_aumento_profesional,
                 tipo_aumento_no_profesional, valor_aumento_no_profesional, escala_base_id, creada_por, creada_en)
            VALUES (@i, @n, 'Borrador', @f, @g, @tp, @vp, @tn, @vn, @b, @c, now()) RETURNING id",
            ("i", inst), ("n", numero), ("f", fecha), ("g", aplicaGlobal), ("tp", conAumento ? "Porcentaje" : null),
            ("vp", conAumento ? PorcentajeEscala2 : null), ("tn", conAumento ? "Porcentaje" : null), ("vn", conAumento ? PorcentajeEscala2 : null),
            ("b", baseId), ("c", creada));
        foreach (var l in lineas)
            await App<object?>(inst, @"INSERT INTO planilla.escala_salarial_linea
                    (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, monto_base_anterior, monto_global_anterior, monto_base,
                     monto_global, ajustada_a_mano)
                VALUES (@i, @e, @c, false, 'BaseMasPluses', @ba, @ga, @b, @g, false)",
                ("i", inst), ("e", id), ("c", l.Cat), ("ba", l.BaseAnt), ("ga", l.GlobalAnt), ("b", l.Base), ("g", l.Global));
        await App<object?>(inst, "UPDATE planilla.escala_salarial SET estado = 'PorAprobar', enviada_por = @v, enviada_en = now() WHERE id = @id",
            ("id", id), ("v", enviada));
        if (aprobar)
            await App<object?>(inst, "UPDATE planilla.escala_salarial SET estado = 'Aprobada', resuelta_por = @r, resuelta_en = now() WHERE id = @id",
                ("id", id), ("r", resuelta));
        return id;
    }
}
