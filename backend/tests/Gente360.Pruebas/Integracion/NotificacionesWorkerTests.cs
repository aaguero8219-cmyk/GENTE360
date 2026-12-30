using Gente360.Api.Notificaciones;
using Gente360.Dominio.Equipo;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Expediente.Atestados;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Notificaciones;
using Gente360.Dominio.Seguridad;
using Gente360.Dominio.Vacaciones;
using Gente360.Infraestructura.Equipo;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Notificaciones.Canales;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Plazas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Gente360.Pruebas.Integracion;

/// <summary>
/// El worker de notificaciones como loop DELGADO: por institucion crea un scope, FIJA el tenant en el contexto scoped
/// ANTES de resolver el DbContext/generadores, y corre generadores + procesador. Lo critico es el AISLAMIENTO
/// MULTIINSTITUCION en un scope no-HTTP: cada institucion recibe SOLO lo suyo (RLS = inst por scope). Tambien se prueba
/// que una institucion que falla NO detiene a las demas. Rol de la app (RLS real) + reloj falso; los metodos internos
/// se invocan directo (sin el timer), con el provider real para ejercitar la resolucion por-scope y el interceptor.
/// </summary>
public class NotificacionesWorkerTests(PostgresFixture pg) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Hoy = new(2026, 12, 2);

    // --- Provider real que calca el registro DI del Program.cs, con la cadena de APP del fixture ---

    private ServiceProvider Construir(bool normativaFalla = false)
    {
        var servicios = new ServiceCollection();
        servicios.AddLogging();
        servicios.AddSingleton<TimeProvider>(new RelojFalso(Ahora));
        servicios.AddSingleton<IHostEnvironment>(new EntornoFalso());
        servicios.Configure<NotificacionesOpciones>(o => { o.TopeReintentos = 5; });

        // Contexto de institucion + interceptor + DbContext POR SCOPE (identico al Program.cs).
        servicios.AddScoped<ContextoInstitucionPeticion>();
        servicios.AddScoped<IContextoInstitucion>(sp => sp.GetRequiredService<ContextoInstitucionPeticion>());
        servicios.AddScoped<InstitucionConnectionInterceptor>();
        servicios.AddDbContext<Gente360DbContext>((sp, o) =>
            o.UseNpgsql(pg.CadenaApp).AddInterceptors(sp.GetRequiredService<InstitucionConnectionInterceptor>()));

        servicios.AddScoped<INotificacionRepositorio, NotificacionRepositorio>();
        servicios.AddScoped<IEntregaRepositorio, EntregaRepositorio>();
        servicios.AddScoped<ICursorNotificacionRepositorio, CursorNotificacionRepositorio>();
        servicios.AddScoped<IRepositorioInstituciones, RepositorioInstituciones>();
        servicios.AddScoped<ResolutorDestinatarios>();
        servicios.AddScoped<Gente360.Dominio.Plazas.IPlazaRepositorio, PlazaRepositorio>();
        servicios.AddScoped<IEquipoConsulta, EquipoConsulta>();

        // El generador de eventos se envuelve en un decorador que puede FALLAR para una institucion (prueba de aislamiento
        // de fallos). Por defecto no falla (InstitucionQueFalla.Id = 0, que no existe).
        servicios.AddScoped<GeneradorEventos>();
        servicios.AddSingleton<InstitucionQueFalla>();
        servicios.AddScoped<IGeneradorNotificaciones, GeneradorConFalla>();
        servicios.AddScoped<GeneradorVencimientos>();
        servicios.AddScoped<GeneradorDigest>();
        // Inc 28: normativa de planillas (lee el esquema planilla con su propio contexto, mismo interceptor).
        servicios.AddDbContext<PlanillasDbContext>((sp, o) =>
            o.UseNpgsql(pg.CadenaApp).AddInterceptors(sp.GetRequiredService<InstitucionConnectionInterceptor>()));
        servicios.AddSingleton<Gente360.Dominio.Comun.IReloj>(sp => new Gente360.Infraestructura.Comun.RelojCR(sp.GetRequiredService<TimeProvider>()));
        if (normativaFalla)
            servicios.AddScoped<GeneradorNormativaPlanillas>(_ => throw new InvalidOperationException("falla sembrada en la normativa"));
        else
            servicios.AddScoped<GeneradorNormativaPlanillas>();

        // Canales FALSOS (no tocan SMTP ni push reales): todo lo encolado se marca Enviada.
        servicios.AddSingleton<ICanalEntrega>(new CanalFalso(CanalEntrega.Correo));
        servicios.AddSingleton<ICanalEntrega>(new CanalFalso(CanalEntrega.Push));
        servicios.AddScoped<ProcesadorEntregas>();

        // Inc 32: copia de la escala aprobada al catalogo (la bitacora real necesita HTTP; aqui basta un doble).
        servicios.AddSingleton<IBitacoraServicio, BitacoraNula>();
        servicios.AddScoped<Gente360.Infraestructura.Planillas.Escala.CopiadorEscalaCatalogo>();

        servicios.AddSingleton<NotificacionesWorker>();
        return servicios.BuildServiceProvider();
    }

    private static async Task<IReadOnlyList<Notificacion>> Notificaciones(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.Notificaciones.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync();
    }

    private static async Task<IReadOnlyList<EntregaNotificacion>> Entregas(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        return await db.EntregasNotificacion.AsNoTracking().Where(x => x.InstitucionId == inst).ToListAsync();
    }

    // --- Siembra de apoyo (contexto admin, sin RLS) ---

    private static async Task<long> Persona(DatosTenant d, long inst)
    {
        await using var db = d.Admin();
        var p = new Persona
        {
            InstitucionId = inst, TipoIdentificacion = TipoIdentificacion.Cedula,
            NumeroIdentificacion = "ID-" + Guid.NewGuid().ToString("N")[..10],
            Nombre = "Nombre", PrimerApellido = "Apellido", Estado = EstadoPersona.Activo,
            FechaIngreso = new DateOnly(2020, 1, 1), FechaBaseAntiguedad = new DateOnly(2020, 1, 1),
            FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task<long> SolicitudVacaciones(DatosTenant d, long inst, long personaId, long solicitadoPor)
    {
        await using var db = d.Admin();
        var s = new SolicitudVacaciones
        {
            InstitucionId = inst, PersonaId = personaId, FechaDesde = new DateOnly(2026, 1, 5),
            FechaHasta = new DateOnly(2026, 1, 9), DiasHabiles = 5, Estado = EstadoSolicitud.Aprobada,
            SolicitadoPor = solicitadoPor, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesVacaciones.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private static async Task FilaBitacora(DatosTenant d, long inst, long? actorUsuarioId, string accion, string entidad, long entidadId)
    {
        await using var db = d.Admin();
        db.Bitacora.Add(new Bitacora
        {
            InstitucionId = inst, UsuarioId = actorUsuarioId, Accion = accion, Entidad = entidad,
            EntidadId = entidadId.ToString(), Fecha = Ahora,
        });
        await db.SaveChangesAsync();
    }

    private static async Task Certificacion(DatosTenant d, long inst, long personaId, DateOnly vence)
    {
        await using var db = d.Admin();
        db.Certificaciones.Add(new Certificacion
        {
            InstitucionId = inst, PersonaId = personaId, Nombre = "Cert", EntidadEmisora = "X",
            FechaVencimiento = vence, EstadoVerificacion = EstadoVerificacion.Verificado, FechaCreacion = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task AccionEnAprobacion(DatosTenant d, long inst, long personaId, long aprobadorPersonaId)
    {
        await using var db = d.Admin();
        var ta = new TipoAprobacion { InstitucionId = inst, Nombre = "TA", Activo = true };
        db.TiposAprobacion.Add(ta);
        await db.SaveChangesAsync();
        var tap = new TipoAccionPersonal
        {
            InstitucionId = inst, Nombre = "Traslado", Codigo = "C-" + Guid.NewGuid().ToString("N")[..8],
            Clase = ClaseMovimiento.Traslado, TipoAprobacionId = ta.Id, Activo = true,
        };
        db.TiposAccionPersonal.Add(tap);
        await db.SaveChangesAsync();
        var s = new SolicitudAccionPersonal
        {
            InstitucionId = inst, PersonaId = personaId, TipoAccionPersonalId = tap.Id, Puesto = "P",
            Clase = "Clase", Jornada = "Tiempo completo", Condicion = Condicion.Propiedad,
            FechaEfectiva = new DateOnly(2026, 2, 1), Estado = EstadoSolicitudAccion.EnAprobacion,
            NivelActual = 1, SolicitadoPor = 0, FechaCreacion = DateTimeOffset.UtcNow,
        };
        db.SolicitudesAccionPersonal.Add(s);
        await db.SaveChangesAsync();
        db.AprobacionesAccion.Add(new AprobacionAccion
        {
            InstitucionId = inst, SolicitudId = s.Id, Orden = 1,
            AprobadorPersonaId = aprobadorPersonaId, Estado = EstadoPasoAprobacion.Pendiente,
        });
        await db.SaveChangesAsync();
    }

    // --- Pruebas ---

    [Fact]
    public async Task EjecutarEventos_cada_institucion_recibe_SOLO_lo_suyo()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("wk-ev-a");
        var b = await d.Institucion("wk-ev-b");

        var pa = await Persona(d, a);
        var ua = await d.UsuarioPoblacion(a, "u@wk-ev-a.test", pa);
        var sa = await SolicitudVacaciones(d, a, pa, ua);
        await FilaBitacora(d, a, ua, "vacaciones_solicitud_aprobada", "solicitudvacaciones", sa);

        var pb = await Persona(d, b);
        var ub = await d.UsuarioPoblacion(b, "u@wk-ev-b.test", pb);
        var sb = await SolicitudVacaciones(d, b, pb, ub);
        await FilaBitacora(d, b, ub, "vacaciones_solicitud_aprobada", "solicitudvacaciones", sb);

        await using var sp = Construir();
        await sp.GetRequiredService<NotificacionesWorker>().EjecutarEventosAsync(default);

        // Aislamiento #1: A ve solo su evento (su usuario), B solo el suyo. Ningun cruce de tenant.
        var notisA = await Notificaciones(d, a);
        var notisB = await Notificaciones(d, b);
        var na = Assert.Single(notisA);
        Assert.Equal(ua, na.UsuarioId);
        Assert.Equal("solicitud_vacaciones_resuelta", na.Tipo);
        var nb = Assert.Single(notisB);
        Assert.Equal(ub, nb.UsuarioId);
        Assert.NotEqual(na.UsuarioId, nb.UsuarioId);

        // La cola de entrega se proceso en cada institucion (canal Correo falso -> Enviada).
        Assert.All(await Entregas(d, a), e => Assert.Equal(EstadoEntrega.Enviada, e.Estado));
        Assert.All(await Entregas(d, b), e => Assert.Equal(EstadoEntrega.Enviada, e.Estado));
    }

    [Fact]
    public async Task EjecutarDiario_genera_vencimientos_y_digest_por_institucion_y_procesa_entregas()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("wk-di-a");
        var b = await d.Institucion("wk-di-b");

        async Task<long> Sembrar(long inst, string correo)
        {
            var aprobador = await Persona(d, inst);
            var uAprob = await d.UsuarioPoblacion(inst, correo, aprobador);
            var solicitante = await Persona(d, inst);
            await AccionEnAprobacion(d, inst, solicitante, aprobador); // -> pendiente_digest al aprobador
            await Certificacion(d, inst, aprobador, Hoy.AddDays(10));  // -> venc_certificacion a la persona (el aprobador)
            return uAprob;
        }
        var ua = await Sembrar(a, "aprob@wk-di-a.test");
        var ub = await Sembrar(b, "aprob@wk-di-b.test");

        await using var sp = Construir();
        await sp.GetRequiredService<NotificacionesWorker>().EjecutarDiarioAsync(Hoy, Ahora, default);

        foreach (var (inst, u) in new[] { (a, ua), (b, ub) })
        {
            var notis = await Notificaciones(d, inst);
            Assert.Contains(notis, n => n.UsuarioId == u && n.Tipo == "pendiente_digest");
            Assert.Contains(notis, n => n.UsuarioId == u && n.Tipo == "venc_certificacion");
            // Todas las notificaciones de esta institucion son de su usuario (sin cruce de tenant).
            Assert.All(notis, n => Assert.Equal(u, n.UsuarioId));
            // La cola de entrega (ambos tipos encolan Correo) se proceso: Enviada.
            var entregas = await Entregas(d, inst);
            Assert.NotEmpty(entregas);
            Assert.All(entregas, e => Assert.Equal(EstadoEntrega.Enviada, e.Estado));
        }
    }

    [Fact]
    public async Task Una_institucion_que_falla_no_detiene_a_las_demas()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("wk-falla-a");
        var b = await d.Institucion("wk-falla-b");

        var pa = await Persona(d, a);
        var ua = await d.UsuarioPoblacion(a, "u@wk-falla-a.test", pa);
        var sa = await SolicitudVacaciones(d, a, pa, ua);
        await FilaBitacora(d, a, ua, "vacaciones_solicitud_aprobada", "solicitudvacaciones", sa);

        var pb = await Persona(d, b);
        var ub = await d.UsuarioPoblacion(b, "u@wk-falla-b.test", pb);
        var sb = await SolicitudVacaciones(d, b, pb, ub);
        await FilaBitacora(d, b, ub, "vacaciones_solicitud_aprobada", "solicitudvacaciones", sb);

        await using var sp = Construir();
        sp.GetRequiredService<InstitucionQueFalla>().Id = a; // el generador reventara SOLO para A

        await sp.GetRequiredService<NotificacionesWorker>().EjecutarEventosAsync(default);

        // A fallo (no genero nada), pero B se proceso igual: aislamiento de fallos.
        Assert.Empty(await Notificaciones(d, a));
        var nb = Assert.Single(await Notificaciones(d, b));
        Assert.Equal(ub, nb.UsuarioId);
    }

    [Fact]
    public async Task Falla_de_la_normativa_de_planillas_no_corta_las_entregas_del_pase_diario()
    {
        var d = new DatosTenant(pg);
        var a = await d.Institucion("wk-norm-a");
        var aprobador = await Persona(d, a);
        var u = await d.UsuarioPoblacion(a, "aprob@wk-norm-a.test", aprobador);
        await AccionEnAprobacion(d, a, await Persona(d, a), aprobador); // -> pendiente_digest al aprobador

        await using var sp = Construir(normativaFalla: true);
        await sp.GetRequiredService<NotificacionesWorker>().EjecutarDiarioAsync(Hoy, Ahora, default);

        // La normativa revento, pero el digest se genero y la cola de entrega de la institucion se proceso igual.
        Assert.Contains(await Notificaciones(d, a), n => n.UsuarioId == u && n.Tipo == "pendiente_digest");
        var entregas = await Entregas(d, a);
        Assert.NotEmpty(entregas);
        Assert.All(entregas, e => Assert.Equal(EstadoEntrega.Enviada, e.Estado));
    }

    /// <summary>Inc 32: la escala aprobada cuya fecha llego se copia al catalogo solo en instituciones con planillas activo.</summary>
    [Fact]
    public async Task Worker_copia_la_escala_al_llegar_la_fecha()
    {
        var d = new DatosTenant(pg);
        var activa = await d.Institucion("wk-esc-on");
        var inactiva = await d.Institucion("wk-esc-off");
        var catActiva = await SembrarEscalaAprobada(d, activa, planillas: true);
        var catInactiva = await SembrarEscalaAprobada(d, inactiva, planillas: false);

        await using var sp = Construir();
        await sp.GetRequiredService<NotificacionesWorker>().EjecutarDiarioAsync(Hoy, Ahora, default);
        await sp.GetRequiredService<NotificacionesWorker>().EjecutarDiarioAsync(Hoy, Ahora, default); // idempotente

        await using var db = d.Admin();
        var a = await db.CategoriasSalariales.AsNoTracking().SingleAsync(c => c.Id == catActiva);
        Assert.Equal(520000m, a.SalarioBase);
        Assert.Equal("Escala 1", a.ResolucionEscala);
        var i = await db.CategoriasSalariales.AsNoTracking().SingleAsync(c => c.Id == catInactiva);
        Assert.Equal(400000m, i.SalarioBase);
        Assert.Null(i.ResolucionEscala);
    }

    private async Task<long> SembrarEscalaAprobada(DatosTenant d, long inst, bool planillas)
    {
        var u1 = await d.Usuario(inst, $"e1{Guid.NewGuid():N}@e.test", true);
        var u2 = await d.Usuario(inst, $"e2{Guid.NewGuid():N}@e.test", true);
        var u3 = await d.Usuario(inst, $"e3{Guid.NewGuid():N}@e.test", true);
        await using var cn = new Npgsql.NpgsqlConnection(pg.CadenaAdmin);
        await cn.OpenAsync();
        async Task<long> Esc(string sql, params (string, object)[] ps)
        {
            await using var cmd = new Npgsql.NpgsqlCommand(sql, cn);
            foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync());
        }
        if (planillas) await Esc("UPDATE institucion SET modulos = '[\"planillas\"]'::jsonb WHERE id = @i RETURNING id", ("i", inst));
        var cat = await Esc("INSERT INTO categoria_salarial (institucion_id, codigo_categoria, tipo, salario_base, vigente_desde, activo, profesional) VALUES (@i, @c, 'BaseMasPluses', 400000, '2020-01-01', true, false) RETURNING id", ("i", inst), ("c", "WK" + Guid.NewGuid().ToString("N")[..8]));
        await Esc("SET session_replication_role = replica; SELECT 1");
        var esc = await Esc(@"INSERT INTO planilla.escala_salarial (institucion_id, numero, estado, fecha_aplicacion, aplica_salario_global, creada_por, creada_en, enviada_por, enviada_en, resuelta_por, resuelta_en)
            VALUES (@i, 1, 'Aprobada', '2026-12-01', false, @a, now(), @b, now(), @c, now()) RETURNING id", ("i", inst), ("a", u1), ("b", u2), ("c", u3));
        await Esc(@"INSERT INTO planilla.escala_salarial_linea (institucion_id, escala_id, categoria_salarial_id, profesional, tipo, monto_base, ajustada_a_mano)
            VALUES (@i, @e, @c, false, 'BaseMasPluses', 520000, false) RETURNING id", ("i", inst), ("e", esc), ("c", cat));
        return cat;
    }

    // --- Dobles ---

    /// <summary>TimeProvider falso: fija el "ahora" (el worker nunca usa DateTime.Now).</summary>
    private sealed class BitacoraNula : IBitacoraServicio
    {
        public Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task Registrar(string accion, string entidad, string? entidadId, string? valorAnterior, string? valorNuevo, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class RelojFalso(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }

    /// <summary>IHostEnvironment minimo para construir el worker; los tests no corren su loop (llaman los metodos internos).</summary>
    private sealed class EntornoFalso : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "Gente360.Pruebas";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    /// <summary>Config mutable de que institucion debe fallar en el generador de eventos (0 = ninguna).</summary>
    private sealed class InstitucionQueFalla
    {
        public long Id { get; set; }
    }

    /// <summary>Decorador del generador de eventos que REVIENTA para una institucion dada (prueba de aislamiento de fallos).</summary>
    private sealed class GeneradorConFalla(GeneradorEventos real, InstitucionQueFalla falla) : IGeneradorNotificaciones
    {
        public Task<int> GenerarEventosAsync(long inst, DateTimeOffset ahora, CancellationToken ct = default) =>
            inst == falla.Id
                ? throw new InvalidOperationException("falla sembrada para la institucion " + inst)
                : real.GenerarEventosAsync(inst, ahora, ct);
    }

    /// <summary>Canal falso que siempre entrega (Enviada); no toca SMTP ni push reales.</summary>
    private sealed class CanalFalso(CanalEntrega canal) : ICanalEntrega
    {
        public CanalEntrega Canal => canal;
        public Task<ResultadoEnvio> EnviarAsync(long inst, Notificacion n, CancellationToken ct) =>
            Task.FromResult(ResultadoEnvio.Enviada);
    }
}
