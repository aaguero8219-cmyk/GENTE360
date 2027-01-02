using Gente360.Dominio.Carrera;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Planillas.Escala;
using Gente360.Dominio.Planillas.Insumos;
using Gente360.Infraestructura.Planillas.AumentoEscala;
using Gente360.Infraestructura.Planillas.Escala;
using Gente360.Pruebas.Integracion;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Gente360.Pruebas.Planillas.SemillaAumentoEscala;

namespace Gente360.Pruebas.Planillas;

/// <summary>Inc 38 (§7.2, §7.3, §10): generador de acciones de personal de una escala aprobada, servicio resuelto del alcance.</summary>
public class GeneradorAccionesEscalaTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateOnly A3 = new(2028, 1, 1);

    private static Task<ResultadoGeneracion> Generar(SemillaAumentoEscala s, Mundo m, long escala) =>
        s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(m.Inst, g => g.GenerarAsync(m.Inst, escala, m.Calc, default));

    private static Task<IReadOnlyList<EvaluacionNombramiento>> Evaluar(SemillaAumentoEscala s, Mundo m, long escala) =>
        s.EnAlcance<IGeneradorAccionesEscala, IReadOnlyList<EvaluacionNombramiento>>(m.Inst, g => g.EvaluarAsync(m.Inst, escala, default));

    private sealed record Fila(long PersonaId, string Resultado, decimal MontoAnterior, decimal MontoNuevo, string EsquemaNuevo, string Clase,
        string Estado, int? EscalaNumero, DateOnly RigeDesde);

    /// <summary>Filas de salario reconocido de la institucion con su accion y la clase del tipo (conexion de administracion).</summary>
    private async Task<List<Fila>> Filas(long inst)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"SELECT r.persona_id, r.resultado, r.monto_anterior, r.monto_nuevo, r.esquema_nuevo, t.clase, s.estado,
                s.escala_numero, r.rige_desde
            FROM planilla.salario_reconocido r
            JOIN public.solicitud_accion_personal s ON s.id = r.accion_id
            JOIN public.tipo_accion_personal t ON t.id = s.tipo_accion_personal_id
            WHERE r.institucion_id = @i AND r.anulado_en IS NULL ORDER BY r.persona_id", cn);
        cmd.Parameters.AddWithValue("i", inst);
        var lista = new List<Fila>();
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
            lista.Add(new Fila(rd.GetInt64(0), rd.GetString(1), rd.GetDecimal(2), rd.GetDecimal(3), rd.GetString(4), rd.GetString(5), rd.GetString(6),
                rd.IsDBNull(7) ? null : rd.GetInt32(7), DateOnly.FromDateTime(rd.GetDateTime(8))));
        return lista;
    }

    [Fact]
    public async Task genera_las_cuatro_del_caso_10()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();

        var r = await Generar(s, m, m.Escala2);

        Assert.Equal(4, r.Generadas);
        Assert.Equal(0, r.YaExistian);
        Assert.Empty(r.NoGeneradas);
        var filas = await Filas(m.Inst);
        Assert.Equal(4, filas.Count);
        Assert.All(filas, f =>
        {
            Assert.Equal("PendienteEnviar", f.Estado);
            Assert.Equal(2, f.EscalaNumero);
            Assert.Equal(A2, f.RigeDesde);
        });
        Fila De(PersonaEscala p) => filas.Single(f => f.PersonaId == p.Id);
        Assert.Equal(("Aumento", 800000m, 840000m, "Compuesto", "AumentoEscala"), Tupla(De(m.P1)));
        Assert.Equal(("AumentoConTraslado", 800000m, 1050000m, "Global", "AumentoEscala"), Tupla(De(m.P2)));
        Assert.Equal(("Congelado", 800000m, 800000m, "Compuesto", "ActualizacionInformacion"), Tupla(De(m.P3)));
        Assert.Equal(("Aumento", 1000000m, 1050000m, "Global", "AumentoEscala"), Tupla(De(m.P4)));

        await using var db = m.D.Admin();
        var acciones = await db.SolicitudesAccionPersonal.AsNoTracking().Where(x => x.InstitucionId == m.Inst && x.EscalaNumero == 2).ToListAsync();
        Assert.Equal(4, acciones.Count);
        Assert.All(acciones, a =>
        {
            Assert.Equal(EstadoSolicitudAccion.PendienteEnviar, a.Estado);
            Assert.Equal(0, a.NivelActual);
            Assert.Equal(A2, a.FechaEfectiva);
            Assert.Equal(m.Calc, a.SolicitadoPor);
            Assert.Equal("Escala salarial n\u00famero 2", a.Justificacion);
        });
        Assert.Equal(m.P1.PlazaId, acciones.Single(a => a.PersonaId == m.P1.Id).PlazaIdDestino);
        var ids = acciones.Select(a => a.Id).ToList();
        Assert.Equal(0, await db.AprobacionesAccion.CountAsync(x => ids.Contains(x.SolicitudId)));
    }

    private static (string, decimal, decimal, string, string) Tupla(Fila f) => (f.Resultado, f.MontoAnterior, f.MontoNuevo, f.EsquemaNuevo, f.Clase);

    [Fact]
    public async Task generar_dos_veces_no_duplica()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        Assert.Equal(4, (await Generar(s, m, m.Escala2)).Generadas);

        var r = await Generar(s, m, m.Escala2);

        Assert.Equal(0, r.Generadas);
        Assert.Equal(0, r.YaExistian);
        Assert.Equal(4, (await Filas(m.Inst)).Count);
    }

    [Fact]
    public async Task la_escala_inicial_no_genera()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var ex = await Assert.ThrowsAsync<EscalaNoGenerableException>(() => Generar(s, m, m.Escala1));
        Assert.Equal("escala_inicial", ex.Codigo);

        var m2 = await s.Crear(escala2Aprobada: false);
        var ex2 = await Assert.ThrowsAsync<EscalaNoGenerableException>(() => Generar(s, m2, m2.Escala2));
        Assert.Equal("escala_no_aprobada", ex2.Codigo);
        Assert.Empty(await Filas(m.Inst));
        Assert.Empty(await Filas(m2.Inst));
    }

    [Fact]
    public async Task motivos_sin_montos()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var sinPerfil = await s.Persona(m, Ingreso, await s.Plaza(m, m.CategoriaC), esquema: null);
        var sinPlaza = await s.Persona(m, Ingreso, null);
        long catFuera;
        await using (var db = m.D.Admin())
        {
            var c = new CategoriaSalarial
            {
                InstitucionId = m.Inst, CodigoCategoria = "X-" + m.Codigo, Tipo = TipoCategoriaSalarial.BaseMasPluses, SalarioBase = 700000m,
                VigenteDesde = Ingreso, Profesional = false, Activo = true,
            };
            db.CategoriasSalariales.Add(c);
            await db.SaveChangesAsync();
            catFuera = c.Id;
        }
        var fuera = await s.Persona(m, Ingreso, await s.Plaza(m, catFuera));
        var globalEnD = await s.Persona(m, Ingreso, await s.Plaza(m, m.CategoriaD), EsquemaSalarial.Global);

        var ev = await Evaluar(s, m, m.Escala2);
        MotivoNoGenerada? Motivo(PersonaEscala p) => ev.Single(x => x.PersonaId == p.Id).Motivo;
        Assert.Equal(MotivoNoGenerada.SinPerfilPago, Motivo(sinPerfil));
        Assert.Equal(MotivoNoGenerada.SinPlaza, Motivo(sinPlaza));
        Assert.Equal(MotivoNoGenerada.CategoriaFueraDeEscala, Motivo(fuera));
        Assert.Equal(MotivoNoGenerada.EsquemaNoCalza, Motivo(globalEnD));
        Assert.All(ev.Where(x => x.Motivo is not null), x => Assert.Null(x.Decision));

        // Sin tipo activo de ActualizacionInformacion: la persona congelada no se genera; las demas si.
        await using (var db = m.D.Admin())
        {
            var t = await db.TiposAccionPersonal.SingleAsync(x => x.Id == m.TipoActualizacion);
            t.Activo = false;
            await db.SaveChangesAsync();
        }
        var r = await Generar(s, m, m.Escala2);
        Assert.Equal(3, r.Generadas);
        Assert.Equal(MotivoNoGenerada.SinTipoAccion, r.NoGeneradas.Single(x => x.PersonaId == m.P3.Id).Motivo);
        Assert.Equal(5, r.NoGeneradas.Count);
        Assert.Equal(new[] { m.P1.Id, m.P2.Id, m.P4.Id }.Order(), (await Filas(m.Inst)).Select(f => f.PersonaId).Order());

        foreach (var motivo in Enum.GetValues<MotivoNoGenerada>())
        {
            Assert.DoesNotMatch(@"\d", MotivosNoGenerada.Mensaje(motivo));
            Assert.Matches("^[a-z_]+$", MotivosNoGenerada.Codigo(motivo));
        }
        Assert.Equal("accion_anterior_pendiente", MotivosNoGenerada.Codigo(MotivoNoGenerada.AccionAnteriorPendiente));
    }

    [Fact]
    public async Task accion_anterior_pendiente_bloquea_la_nueva()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        Assert.Equal(4, (await Generar(s, m, m.Escala2)).Generadas);
        // Se aplica la de P4; la de P1 queda sin aplicar.
        var filaP4 = await s.App<long>(m.Inst, "SELECT id FROM planilla.salario_reconocido WHERE persona_id = @p AND escala_id = @e",
            ("p", m.P4.Id), ("e", m.Escala2));
        await s.Aplicar(m, filaP4);
        var escala3 = await s.EscalaNueva(m, 3, A3, true, m.Escala2, aprobar: true,
            (m.CategoriaC, BaseC2, GlobalC2, 882000m, 1102500m), (m.CategoriaD, BaseD2, null, 992250m, null));

        var ev = await Evaluar(s, m, escala3);

        var p1 = ev.Single(x => x.PersonaId == m.P1.Id);
        Assert.Equal(MotivoNoGenerada.AccionAnteriorPendiente, p1.Motivo);
        Assert.Null(p1.Decision);
        var p4 = ev.Single(x => x.PersonaId == m.P4.Id);
        Assert.Null(p4.Motivo);
        Assert.Equal(ResultadoAumento.Aumento, p4.Decision!.Resultado);
        Assert.Equal(GlobalC2, p4.MontoAnterior);
        Assert.Equal(1102500m, p4.Decision.MontoNuevo);
    }

    [Fact]
    public async Task porcentual_y_carrera_entran_al_compuesto()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var plaza = await s.Plaza(m, m.CategoriaC);
        var p = await s.Persona(m, Ingreso, plaza, EsquemaSalarial.Compuesto);
        await s.PlusPorcentualEnPlaza(m, p.Id, plaza, 10m);
        await s.ValorPunto(m, 2273m);
        await s.Carrera(m, p.Id, A1, "Alta", 17m, 1m, reconocimientoId: 1);
        // Otro reconocimiento dado de baja antes de A: no aporta.
        await s.Carrera(m, p.Id, A1, "Alta", 5m, 1m, reconocimientoId: 2);
        await s.Carrera(m, p.Id, A1.AddMonths(2), "Baja", 5m, 1m, reconocimientoId: 2);

        var ev = (await Evaluar(s, m, m.Escala2)).Single(x => x.PersonaId == p.Id);

        Assert.Null(ev.Motivo);
        Assert.Equal(800000m + 80000m + 38641m, ev.Decision!.CompuestoAnterior);
        Assert.Equal(840000m + 84000m + 38641m, ev.Decision.CompuestoProyectado);
        Assert.Equal(ResultadoAumento.Aumento, ev.Decision.Resultado);
    }

    [Fact]
    public async Task ingreso_en_la_fecha_de_aplicacion_se_omite()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var nuevo = await s.Persona(m, A2, await s.Plaza(m, m.CategoriaC));

        var ev = await Evaluar(s, m, m.Escala2);
        Assert.DoesNotContain(ev, x => x.PersonaId == nuevo.Id);
        Assert.Equal(4, ev.Count);

        var r = await Generar(s, m, m.Escala2);
        Assert.Equal(4, r.Generadas);
        Assert.DoesNotContain(r.NoGeneradas, x => x.PersonaId == nuevo.Id);
    }

    [Fact]
    public async Task SinAccionAsync_lista_solo_a_quien_falta()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        Assert.Equal(4, (await Generar(s, m, m.Escala2)).Generadas);
        var tarde = await s.Persona(m, A1.AddDays(10), await s.Plaza(m, m.CategoriaC));
        await s.Persona(m, A2, await s.Plaza(m, m.CategoriaC)); // entra en A: ya cobra la escala 2

        var faltan = await s.EnAlcance<IGeneradorAccionesEscala, IReadOnlyList<(long PersonaId, long NombramientoId)>>(m.Inst,
            g => g.SinAccionAsync(m.Inst, m.Escala2, default));

        Assert.Equal([(tarde.Id, tarde.NombramientoId)], faltan);
    }

    [Fact]
    public async Task otra_institucion_no_genera_ni_ve()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var a = await s.Crear();
        var b = await s.Crear();

        var ex = await Assert.ThrowsAsync<EscalaNoGenerableException>(() =>
            s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(b.Inst, g => g.GenerarAsync(b.Inst, a.Escala2, b.Calc, default)));
        Assert.Equal("escala_no_aprobada", ex.Codigo);
        Assert.Empty(await Filas(a.Inst));

        var r = await Generar(s, b, b.Escala2);
        Assert.Equal(4, r.Generadas);
        Assert.Empty(await Filas(a.Inst));
        var deB = await Filas(b.Inst);
        Assert.Equal(4, deB.Count);
        Assert.All(deB, f => Assert.Contains(f.PersonaId, b.Personas.Select(x => x.Id)));
        Assert.Empty(await s.EnAlcance<IGeneradorAccionesEscala, IReadOnlyList<(long PersonaId, long NombramientoId)>>(b.Inst,
            g => g.SinAccionAsync(b.Inst, a.Escala2, default)));
    }

    [Fact]
    public async Task fila_concurrente_cuenta_como_ya_existia_y_no_deja_accion_huerfana()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        // Costura: al leer la base de P1 (despues de filtrar las filas existentes y antes de escribir) otra "generacion" crea su
        // accion y su fila viva de (escala 2, P1, C). La escritura de P1 choca con ux_salario_reconocido_escala_persona.
        await using var base0 = new FabricaApi(pg.CadenaApp);
        await using var fabrica = base0.WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
            sv.AddScoped<ISalarioReconocido>(sp => new SalarioConCostura(ActivatorUtilities.CreateInstance<SalarioReconocidoLector>(sp),
                m.P1.NombramientoId, () => s.AumentoC(m, m.P1)))));

        var r = await s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(m.Inst,
            g => g.GenerarAsync(m.Inst, m.Escala2, m.Calc, default), fabrica);

        Assert.Equal(1, r.YaExistian);
        Assert.Equal(3, r.Generadas);
        Assert.Equal(4, (await Filas(m.Inst)).Count);
        await using var db = m.D.Admin();
        Assert.Equal(1, await db.SolicitudesAccionPersonal.CountAsync(x => x.InstitucionId == m.Inst && x.PersonaId == m.P1.Id && x.EscalaNumero == 2));
        Assert.Equal(4, await db.SolicitudesAccionPersonal.CountAsync(x => x.InstitucionId == m.Inst && x.EscalaNumero == 2));
    }

    /// <summary>
    /// Por que el generador no deduplica candidatos por (persona, categoria): la BD no admite dos nombramientos vigentes a la vez
    /// de la misma persona (<c>ex_nombramiento_sin_solape</c>), asi que en A hay a lo sumo uno por persona.
    /// </summary>
    [Fact]
    public async Task una_persona_no_tiene_dos_nombramientos_vigentes_a_la_vez()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        var plaza = await s.Plaza(m, m.CategoriaC);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => s.Nombrar(m, m.P1.Id, plaza, new DateOnly(2021, 1, 1)));

        Assert.Equal("ex_nombramiento_sin_solape", Assert.IsType<PostgresException>(ex.InnerException).ConstraintName);
    }

    // ----- Revision final (infra C1 / API I-3, tests I-5) -----

    /// <summary>
    /// Deja la escala 2 con 0 % para el grupo (base de C igual a la de la escala 1), conservando el salario global: el caso del
    /// salario global nuevo con las bases del compuesto congeladas. Con el rol administrador y sin triggers (la escala ya esta aprobada).
    /// </summary>
    private async Task EscalaDosSinAumentoDeBase(Mundo m)
    {
        await using var cn = new NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"SET session_replication_role = replica;
            UPDATE planilla.escala_salarial SET valor_aumento_no_profesional = 0, valor_aumento_profesional = 0 WHERE id = @e;
            UPDATE planilla.escala_salarial_linea SET monto_base = monto_base_anterior WHERE escala_id = @e;
            SET session_replication_role = origin;", cn);
        cmd.Parameters.AddWithValue("e", m.Escala2);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task escala_sin_aumento_con_salario_global_genera_sin_cambio_y_no_corta()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        await EscalaDosSinAumentoDeBase(m);

        var r = await Generar(s, m, m.Escala2);

        Assert.Equal(4, r.Generadas);
        Assert.Empty(r.NoGeneradas);
        var filas = await Filas(m.Inst);
        Fila De(PersonaEscala p) => filas.Single(f => f.PersonaId == p.Id);
        // P1 y P2 quedan bajo el global con la base igual: sin cambio (no "Aumento" sin aumento, que el CHECK rechazaria).
        Assert.Equal(("SinCambio", 800000m, 800000m, "Compuesto", "ActualizacionInformacion"), Tupla(De(m.P1)));
        Assert.Equal(("SinCambio", 800000m, 800000m, "Compuesto", "ActualizacionInformacion"), Tupla(De(m.P2)));
        Assert.Equal(("Congelado", 800000m, 800000m, "Compuesto", "ActualizacionInformacion"), Tupla(De(m.P3)));
        Assert.Equal(("Aumento", 1000000m, 1050000m, "Global", "AumentoEscala"), Tupla(De(m.P4)));
    }

    /// <summary>Decorador de <see cref="ISalarioReconocido"/> que devuelve monto 0 para un nombramiento (la fila viola el CHECK de montos).</summary>
    private sealed class SalarioEnCero(ISalarioReconocido interno, long nombramientoId) : ISalarioReconocido
    {
        public async Task<SalarioBase?> BaseAsync(long institucionId, long nombramiento, DateOnly fecha, CancellationToken ct)
        {
            var b = await interno.BaseAsync(institucionId, nombramiento, fecha, ct);
            return nombramiento == nombramientoId && b is not null ? b with { Monto = 0m } : b;
        }
    }

    [Fact]
    public async Task error_de_base_en_una_persona_no_corta_la_generacion()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        await using var base0 = new FabricaApi(pg.CadenaApp);
        await using var fabrica = base0.WithWebHostBuilder(b => b.ConfigureTestServices(sv =>
            sv.AddScoped<ISalarioReconocido>(sp => new SalarioEnCero(ActivatorUtilities.CreateInstance<SalarioReconocidoLector>(sp), m.P1.NombramientoId))));

        var r = await s.EnAlcance<IGeneradorAccionesEscala, ResultadoGeneracion>(m.Inst,
            g => g.GenerarAsync(m.Inst, m.Escala2, m.Calc, default), fabrica);

        Assert.Equal(3, r.Generadas);
        var fallida = Assert.Single(r.NoGeneradas);
        Assert.Equal(m.P1.Id, fallida.PersonaId);
        Assert.Equal(MotivoNoGenerada.ErrorAlGenerar, fallida.Motivo);
        Assert.Null(fallida.Decision);
        Assert.Equal("error_al_generar", MotivosNoGenerada.Codigo(MotivoNoGenerada.ErrorAlGenerar));
        Assert.DoesNotMatch(@"\d", MotivosNoGenerada.Mensaje(MotivoNoGenerada.ErrorAlGenerar));
        // La persona fallida no deja accion ni fila (se revirtio); las demas si.
        Assert.Equal(new[] { m.P2.Id, m.P3.Id, m.P4.Id }.Order(), (await Filas(m.Inst)).Select(f => f.PersonaId).Order());
        await using var db = m.D.Admin();
        Assert.Equal(0, await db.SolicitudesAccionPersonal.CountAsync(x => x.InstitucionId == m.Inst && x.PersonaId == m.P1.Id));

        // Corregido el dato, reintentar genera solo la que faltaba.
        var r2 = await Generar(s, m, m.Escala2);
        Assert.Equal(1, r2.Generadas);
        Assert.Equal(4, (await Filas(m.Inst)).Count);
    }

    [Fact]
    public async Task compuesto_incalculable_sin_valor_del_punto_no_genera()
    {
        await using var s = new SemillaAumentoEscala(pg);
        var m = await s.Crear();
        // Persona Compuesto en C con carrera vigente y SIN valor del punto: la carrera no se puede valorar.
        var p = await s.Persona(m, Ingreso, await s.Plaza(m, m.CategoriaC), EsquemaSalarial.Compuesto);
        await s.Carrera(m, p.Id, A1, "Alta", 17m, 1m, reconocimientoId: 1);
        var sinCategoria = await s.Persona(m, Ingreso, await s.Plaza(m, null));

        var ev = await Evaluar(s, m, m.Escala2);
        var e = ev.Single(x => x.PersonaId == p.Id);
        Assert.Equal(MotivoNoGenerada.CompuestoIncalculable, e.Motivo);
        Assert.Null(e.Decision);
        var sc = ev.Single(x => x.PersonaId == sinCategoria.Id);
        Assert.Equal(MotivoNoGenerada.SinCategoria, sc.Motivo);
        Assert.Null(sc.Decision);

        var r = await Generar(s, m, m.Escala2);
        Assert.Equal(4, r.Generadas);
        Assert.Equal(MotivoNoGenerada.CompuestoIncalculable, r.NoGeneradas.Single(x => x.PersonaId == p.Id).Motivo);
        Assert.Equal(MotivoNoGenerada.SinCategoria, r.NoGeneradas.Single(x => x.PersonaId == sinCategoria.Id).Motivo);
        Assert.DoesNotContain(await Filas(m.Inst), f => f.PersonaId == p.Id || f.PersonaId == sinCategoria.Id);
        await using var db = m.D.Admin();
        Assert.Equal(0, await db.SolicitudesAccionPersonal.CountAsync(x => x.InstitucionId == m.Inst
            && (x.PersonaId == p.Id || x.PersonaId == sinCategoria.Id)));
        Assert.DoesNotMatch(@"\d", MotivosNoGenerada.Mensaje(MotivoNoGenerada.CompuestoIncalculable));
        Assert.DoesNotMatch(@"\d", MotivosNoGenerada.Mensaje(MotivoNoGenerada.SinCategoria));
    }

    /// <summary>Decorador de <see cref="ISalarioReconocido"/> que ejecuta <paramref name="antes"/> la primera vez que se lee el nombramiento dado.</summary>
    private sealed class SalarioConCostura(ISalarioReconocido interno, long nombramientoId, Func<Task> antes) : ISalarioReconocido
    {
        private int _hecho;

        public async Task<SalarioBase?> BaseAsync(long institucionId, long nombramiento, DateOnly fecha, CancellationToken ct)
        {
            if (nombramiento == nombramientoId && Interlocked.Exchange(ref _hecho, 1) == 0) await antes();
            return await interno.BaseAsync(institucionId, nombramiento, fecha, ct);
        }
    }
}
