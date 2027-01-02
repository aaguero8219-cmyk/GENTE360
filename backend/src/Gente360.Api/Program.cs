using System.Threading.RateLimiting;
using Gente360.Api.Endpoints;
using Gente360.Api.Middleware;
using Gente360.Api.Seguridad;
using Gente360.Dominio.Catalogos;
using Gente360.Dominio.Comun;
using Gente360.Dominio.Expediente;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Organigrama;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Catalogos;
using Gente360.Infraestructura.Comun;
using Gente360.Infraestructura.Expediente;
using Gente360.Infraestructura.Instituciones;
using Gente360.Infraestructura.Organigrama;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Semilla;
using Gente360.Infraestructura.Seguridad;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// QuestPDF (generador de PDF de constancias): licencia Community, una sola vez y temprano (antes de generar cualquier PDF).
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

// Modo semilla: `dotnet run -- --sembrar` carga catalogos base, la institucion demo y los admins DEV, y termina.
// Usa la cadena ADMIN (ConnectionStrings:Gente360Admin, via user-secrets o variable de entorno; nunca en el repo).
if (args.Contains("--sembrar"))
{
    // Crea admins DEMO: solo en Development, para que una corrida contra QA/produccion no los cree jamas.
    if (!builder.Environment.IsDevelopment())
    {
        Console.Error.WriteLine("--sembrar solo se permite con ASPNETCORE_ENVIRONMENT=Development.");
        Environment.ExitCode = 1;
        return;
    }
    var admin = builder.Configuration.GetConnectionString("Gente360Admin")
        ?? throw new InvalidOperationException("Falta ConnectionStrings:Gente360Admin.");
    // Archivo de credenciales anclado a la raiz del repo (la que contiene database/seed), o ruta explicita en config.
    var ruta = builder.Configuration["Semilla:RutaCredenciales"] ?? RutaCredencialesEnRepo();
    var creados = await Sembrador.EjecutarAsync(admin, ruta);
    Console.WriteLine($"Semilla aplicada. Usuarios creados: {creados}." + (creados > 0 ? $" Credenciales DEV en: {ruta}" : ""));
    return;
}

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// CORS para el frontend (SPA Angular). Origenes en Cors:Origenes (array), default http://localhost:4200.
// El front usa Bearer (no cookies), asi que no hace falta AllowCredentials.
var origenesFront = builder.Configuration.GetSection("Cors:Origenes").Get<string[]>()
    ?? ["http://localhost:4200"];
builder.Services.AddCors(o => o.AddPolicy("frontend", p => p
    .WithOrigins(origenesFront).AllowAnyHeader().AllowAnyMethod()));

// Contexto de institucion y su interceptor viven POR PETICION (scoped): jamas singleton,
// para no congelar ni filtrar el tenant entre peticiones.
builder.Services.AddScoped<ContextoInstitucionPeticion>();
builder.Services.AddScoped<IContextoInstitucion>(sp => sp.GetRequiredService<ContextoInstitucionPeticion>());
builder.Services.AddScoped<InstitucionConnectionInterceptor>();
// Misma configuracion para el DbContext por peticion y para la fabrica SCOPED (la usa BitacoraServicio):
// ambos resuelven el interceptor y el IContextoInstitucion de la peticion actual (jamas un singleton).
void ConfigurarDb(IServiceProvider sp, DbContextOptionsBuilder opciones) =>
    opciones.UseNpgsql(builder.Configuration.GetConnectionString("Gente360"))
        .AddInterceptors(sp.GetRequiredService<InstitucionConnectionInterceptor>());
builder.Services.AddDbContextFactory<Gente360DbContext>(ConfigurarDb, ServiceLifetime.Scoped);
builder.Services.AddDbContext<Gente360DbContext>(ConfigurarDb);
builder.Services.AddDbContext<PlanillasDbContext>((sp, o) => o
    .UseNpgsql(builder.Configuration.GetConnectionString("Gente360"),
        n => n.MigrationsHistoryTable(PlanillasDbContext.TablaHistorial, PlanillasDbContext.Esquema))
    .AddInterceptors(sp.GetRequiredService<InstitucionConnectionInterceptor>()));
builder.Services.AddScoped<IInstitucionRepositorio, InstitucionRepositorio>();
builder.Services.AddScoped<ICatalogoRepositorio, CatalogoRepositorio>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.IReglasCarrera, Gente360.Infraestructura.Carrera.ReglasCarreraRepositorio>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.IReconocimientoRepositorio, Gente360.Infraestructura.Carrera.ReconocimientoRepositorio>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.MarcadorSinVencimientoCarrera>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.ICierreVencimientosCarrera, Gente360.Infraestructura.Carrera.CierreVencimientosCarrera>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.IRevisionPorMovimiento, Gente360.Infraestructura.Carrera.RevisionPorMovimiento>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.ImportadorPuntosCarrera>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.ImportadorEvaluacionSalario>();
builder.Services.AddSingleton<Gente360.Infraestructura.Carrera.IControlSalarioGlobal, Gente360.Infraestructura.Carrera.ControlSalarioGlobal>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.IEstudioCarrera, Gente360.Infraestructura.Carrera.EstudioCarrera>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.IResolucionCarrera, Gente360.Infraestructura.Carrera.ResolucionCarrera>();
builder.Services.AddScoped<Gente360.Dominio.Carrera.IGeneradorResolucionCarreraPdf, Gente360.Infraestructura.Carrera.GeneradorResolucionCarreraPdf>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.ExportadorNovedadesCarrera>();
builder.Services.AddScoped<Gente360.Infraestructura.Carrera.SembradorReconocimientosExistentes>();
builder.Services.AddScoped<ITipoUnidadRepositorio, TipoUnidadRepositorio>();
builder.Services.AddScoped<IJefaturaUnidadRepositorio, JefaturaUnidadRepositorio>();
builder.Services.AddScoped<IDelegacionRepositorio, DelegacionRepositorio>();
builder.Services.AddScoped<ISnapshotCadenaRepositorio, SnapshotCadenaRepositorio>();
builder.Services.AddScoped<IResolutorCadenaAprobacion, ResolutorCadenaAprobacion>();
builder.Services.AddScoped<Gente360.Dominio.ManualPuestos.IResolutorAprobadorManual, Gente360.Infraestructura.ManualPuestos.ResolutorAprobadorManual>();
builder.Services.AddScoped<IPersonaRepositorio, PersonaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.IDocumentoIngresoRepositorio, Gente360.Infraestructura.Expediente.DocumentoIngresoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.Actualizaciones.ISolicitudActualizacionRepositorio, Gente360.Infraestructura.Expediente.SolicitudActualizacionRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.IDependienteFamiliarRepositorio, Gente360.Infraestructura.Expediente.DependienteFamiliarRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.ICondicionDiscapacidadRepositorio, Gente360.Infraestructura.Expediente.CondicionDiscapacidadRepositorio>();
builder.Services.AddScoped<INombramientoRepositorio, NombramientoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Plazas.IPlazaRepositorio, Gente360.Infraestructura.Plazas.PlazaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.ManualPuestos.IAusenciaTitular, Gente360.Infraestructura.ManualPuestos.AusenciaTitular>();
builder.Services.AddScoped<Gente360.Dominio.ManualPuestos.IEstructuraPuestos, Gente360.Infraestructura.ManualPuestos.EstructuraPuestos>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.IJornadaRepositorio, Gente360.Infraestructura.Asistencia.JornadaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.IAsignacionJornadaRepositorio, Gente360.Infraestructura.Asistencia.AsignacionJornadaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.IMarcaRepositorio, Gente360.Infraestructura.Asistencia.MarcaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.ISitioTrabajoRepositorio, Gente360.Infraestructura.Asistencia.SitioTrabajoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.IMotivoAsistenciaRepositorio, Gente360.Infraestructura.Asistencia.MotivoAsistenciaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.IDiaAsistenciaRepositorio, Gente360.Infraestructura.Asistencia.DiaAsistenciaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.IAsignacionSitioRepositorio, Gente360.Infraestructura.Asistencia.AsignacionSitioRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.IResolutorSitio, Gente360.Infraestructura.Asistencia.ResolutorSitio>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.ISolicitudAsistenciaRepositorio, Gente360.Infraestructura.Asistencia.SolicitudAsistenciaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.ICoberturasAsistencia, Gente360.Infraestructura.Asistencia.CoberturasAsistencia>();
builder.Services.AddScoped<Gente360.Dominio.Asistencia.CalculadoraAsistencia>();
builder.Services.AddScoped<Gente360.Dominio.Notificaciones.INotificacionRepositorio, Gente360.Infraestructura.Notificaciones.NotificacionRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Notificaciones.ISuscripcionPushRepositorio, Gente360.Infraestructura.Notificaciones.SuscripcionPushRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Notificaciones.IEntregaRepositorio, Gente360.Infraestructura.Notificaciones.EntregaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Notificaciones.ICursorNotificacionRepositorio, Gente360.Infraestructura.Notificaciones.CursorNotificacionRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Notificaciones.IRepositorioInstituciones, Gente360.Infraestructura.Notificaciones.RepositorioInstituciones>();
builder.Services.AddScoped<Gente360.Infraestructura.Notificaciones.ResolutorDestinatarios>();
builder.Services.AddScoped<Gente360.Dominio.Notificaciones.IGeneradorNotificaciones, Gente360.Infraestructura.Notificaciones.GeneradorEventos>();
builder.Services.AddScoped<Gente360.Infraestructura.Notificaciones.GeneradorVencimientos>();
builder.Services.AddScoped<Gente360.Infraestructura.Notificaciones.GeneradorVencimientosCarrera>();
builder.Services.AddScoped<Gente360.Infraestructura.Notificaciones.GeneradorDigest>();
builder.Services.AddScoped<Gente360.Infraestructura.Notificaciones.GeneradorAsistencia>();
builder.Services.AddScoped<Gente360.Infraestructura.Notificaciones.GeneradorNormativaPlanillas>();
// Inc 28: parametros legales nacionales (solo aprobados, por vigencia) para planillas.
builder.Services.AddScoped<Gente360.Dominio.Planillas.Parametros.IParametrosLegales, Gente360.Infraestructura.Planillas.ParametrosLegales>();
// Inc 33.2: sincronizacion de novedades de Gente 360 a planilla (a pedido y en el pase diario).
builder.Services.AddScoped<Gente360.Infraestructura.Planillas.SincronizadorNovedadesPlanilla>();
builder.Services.AddScoped<Gente360.Infraestructura.Planillas.Escala.ArmadorEscalaSalarial>();
// Inc 33.2: insumos de Gente 360 por nombramiento (solo lectura) y reporte de datos faltantes (el Inc 35 lo reutiliza).
builder.Services.AddScoped<Gente360.Dominio.Planillas.Insumos.IFuenteInsumos, Gente360.Infraestructura.Planillas.FuenteInsumosGente360>();
// Inc 32: la escala aprobada alimenta el monto vigente (IEscalaSalarial) y la guarda del catalogo (IEscalasAprobadas); sin escala aprobada devuelve null/false.
builder.Services.AddScoped<Gente360.Infraestructura.Planillas.Escala.EscalaSalarialAprobada>();
builder.Services.AddScoped<Gente360.Dominio.Planillas.Insumos.IEscalaSalarial>(sp => sp.GetRequiredService<Gente360.Infraestructura.Planillas.Escala.EscalaSalarialAprobada>());
builder.Services.AddScoped<Gente360.Dominio.Planillas.Escala.IEscalasAprobadas>(sp => sp.GetRequiredService<Gente360.Infraestructura.Planillas.Escala.EscalaSalarialAprobada>());
builder.Services.AddScoped<Gente360.Dominio.Planillas.Escala.ILineasEscala>(sp => sp.GetRequiredService<Gente360.Infraestructura.Planillas.Escala.EscalaSalarialAprobada>());
builder.Services.AddScoped<Gente360.Infraestructura.Planillas.Escala.CopiadorEscalaCatalogo>();
// Inc 38: salario base reconocido de un nombramiento a una fecha (regla 7.1); el motor (Inc 35) toma la base de aqui.
builder.Services.AddScoped<Gente360.Dominio.Planillas.Escala.ISalarioReconocido, Gente360.Infraestructura.Planillas.Escala.SalarioReconocidoLector>();
// Inc 38: generador de las acciones de personal de una escala aprobada (una transaccion por accion, repetible).
builder.Services.AddScoped<Gente360.Infraestructura.Planillas.AumentoEscala.IGeneradorAccionesEscala, Gente360.Infraestructura.Planillas.AumentoEscala.GeneradorAccionesEscala>();
builder.Services.AddScoped<Gente360.Dominio.Planillas.Insumos.IReporteDatosFaltantes, Gente360.Infraestructura.Planillas.ReporteDatosFaltantes>();
// Inc 34: estructura salarial legal del puesto (lectura; costura para el Inc 35).
builder.Services.AddScoped<Gente360.Dominio.Planillas.Pluses.IEstructuraSalarial, Gente360.Infraestructura.Planillas.EstructuraSalarial>();
// Inc 35: lectura que arma los insumos de cada persona y los parametros del periodo para el motor puro.
builder.Services.AddScoped<Gente360.Infraestructura.Planillas.Motor.ArmadorInsumosPersona>();
builder.Services.AddScoped<Gente360.Infraestructura.Planillas.Motor.LectorParametrosPeriodo>();
// Inc 35: corridas de precalculo en segundo plano (procesador singleton que abre un scope con el tenant por corrida).
builder.Services.AddSingleton(new Gente360.Infraestructura.Planillas.Motor.OpcionesReintentoCorrida());
builder.Services.AddSingleton<Gente360.Infraestructura.Planillas.Motor.ProcesadorCorrida>();
builder.Services.AddHostedService<Gente360.Api.Planillas.CorridasWorker>();
// Inc 33.2: aviso diario dos dias antes del corte de novedades si hay pendientes.
builder.Services.AddScoped<Gente360.Infraestructura.Notificaciones.GeneradorCortePlanillas>();
// Canales de entrega (correo/push) y procesador de la cola. Los canales se inyectan como IEnumerable<ICanalEntrega>:
// el procesador despacha cada entrega al que coincide por Canal. Un canal sin configurar NO falla, solo omite.
builder.Services.AddScoped<Gente360.Dominio.Notificaciones.ICanalEntrega, Gente360.Infraestructura.Notificaciones.Canales.CanalCorreo>();
builder.Services.AddScoped<Gente360.Dominio.Notificaciones.ICanalEntrega, Gente360.Infraestructura.Notificaciones.Canales.CanalPush>();
builder.Services.AddScoped<Gente360.Infraestructura.Notificaciones.Canales.ProcesadorEntregas>();
// Worker transversal (BackgroundService): loop delgado que, por institucion y en un scope con el tenant fijado, corre
// los generadores + el procesador. Idle en Testing (los tests invocan sus metodos internos directamente).
builder.Services.AddHostedService<Gente360.Api.Notificaciones.NotificacionesWorker>();
// Worker de Reclutamiento (poll horario de respaldo + sync nocturna): siempre registrado; se auto-omite si no esta habilitado.
builder.Services.AddHostedService<Gente360.Api.Reclutamiento.ReclutamientoWorker>();
// Config de notificaciones. Los secretos (Correo__Password, Vapid__ClavePrivada) van en user-secrets / variables de
// entorno, NUNCA en el repo. Un canal sin configurar queda "Omitida" al entregar: la ausencia de config NO debe tumbar
// el arranque. Por eso la validacion (fuera de Development/Testing) es de CONSISTENCIA cuando la seccion esta a medias,
// nunca una exigencia de que exista.
builder.Services.AddOptions<Gente360.Infraestructura.Notificaciones.NotificacionesOpciones>()
    .Bind(builder.Configuration.GetSection(Gente360.Infraestructura.Notificaciones.NotificacionesOpciones.Seccion));
var correoOpc = builder.Services.AddOptions<Gente360.Infraestructura.Notificaciones.CorreoOpciones>()
    .Bind(builder.Configuration.GetSection(Gente360.Infraestructura.Notificaciones.CorreoOpciones.Seccion));
var vapidOpc = builder.Services.AddOptions<Gente360.Infraestructura.Notificaciones.VapidOpciones>()
    .Bind(builder.Configuration.GetSection(Gente360.Infraestructura.Notificaciones.VapidOpciones.Seccion));
if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
{
    // Correo: si se configuro un Host, debe haber un remitente (From); si no hay Host, se omite (valido).
    correoOpc.Validate(o => string.IsNullOrWhiteSpace(o.Host)
            || !string.IsNullOrWhiteSpace(o.Remitente) || !string.IsNullOrWhiteSpace(o.Usuario),
        "Correo: si se define Host, tambien debe definirse Remitente (o Usuario) para el From.").ValidateOnStart();
    // Vapid: o esta completo (par de claves + sujeto) o totalmente ausente; una configuracion a medias es un error.
    vapidOpc.Validate(o =>
        {
            var algo = !string.IsNullOrWhiteSpace(o.ClavePublica) || !string.IsNullOrWhiteSpace(o.ClavePrivada)
                || !string.IsNullOrWhiteSpace(o.Sujeto);
            return !algo || o.Configurado;
        },
        "Vapid: configure ClavePublica, ClavePrivada y Sujeto juntos, o deje la seccion vacia.").ValidateOnStart();
}
builder.Services.AddScoped<Gente360.Dominio.Expediente.Antiguedad.IPeriodoNoComputableRepositorio, PeriodoNoComputableRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.Atestados.IAtestadoRepositorio, AtestadoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Vacaciones.IProgramaVacacionesRepositorio, Gente360.Infraestructura.Vacaciones.ProgramaVacacionesRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Vacaciones.IFeriadoRepositorio, Gente360.Infraestructura.Vacaciones.FeriadoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Vacaciones.IAprobadorVacacionesRepositorio, Gente360.Infraestructura.Vacaciones.AprobadorVacacionesRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Vacaciones.ISolicitudVacacionesRepositorio, Gente360.Infraestructura.Vacaciones.SolicitudVacacionesRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Vacaciones.IPeriodoVacacionesRepositorio, Gente360.Infraestructura.Vacaciones.PeriodoVacacionesRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Vacaciones.ISaldoVacacionesServicio, Gente360.Infraestructura.Vacaciones.SaldoVacacionesServicio>();
builder.Services.AddScoped<Gente360.Infraestructura.Vacaciones.BackfillVacacionesPeriodos>();
builder.Services.AddScoped<Gente360.Dominio.Vacaciones.IProcesoColectivoRepositorio, Gente360.Infraestructura.Vacaciones.ProcesoColectivoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Permisos.ITipoPermisoRepositorio, Gente360.Infraestructura.Permisos.TipoPermisoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Permisos.ISolicitudPermisoRepositorio, Gente360.Infraestructura.Permisos.SolicitudPermisoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Permisos.ISaldoPermisosServicio, Gente360.Infraestructura.Permisos.SaldoPermisosServicio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.Incapacidades.ITipoIncapacidadRepositorio, Gente360.Infraestructura.Incapacidades.TipoIncapacidadRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.Incapacidades.IIncapacidadRepositorio, Gente360.Infraestructura.Incapacidades.IncapacidadRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.AccionesPersonal.ITipoAprobacionRepositorio, Gente360.Infraestructura.AccionesPersonal.TipoAprobacionRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.HorasExtra.ICadenaHorasExtraRepositorio, Gente360.Infraestructura.HorasExtra.CadenaHorasExtraRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.HorasExtra.IParametrosHoraExtraRepositorio, Gente360.Infraestructura.HorasExtra.ParametrosHoraExtraRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Seguridad.IParametrosStepUpRepositorio, Gente360.Infraestructura.Seguridad.ParametrosStepUpRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.HorasExtra.ISolicitudHoraExtraRepositorio, Gente360.Infraestructura.HorasExtra.SolicitudHoraExtraRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.AccionesPersonal.ITipoAccionPersonalRepositorio, Gente360.Infraestructura.AccionesPersonal.TipoAccionPersonalRepositorio>();
// Inc 38: aplicacion atomica de la accion de escala en los dos esquemas (dependencia opcional del repositorio de acciones).
builder.Services.AddScoped<Gente360.Infraestructura.Planillas.AumentoEscala.IAplicacionSalarioReconocido, Gente360.Infraestructura.Planillas.AumentoEscala.AplicacionSalarioReconocido>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.AccionesPersonal.ISolicitudAccionPersonalRepositorio, Gente360.Infraestructura.AccionesPersonal.SolicitudAccionPersonalRepositorio>();
// Generador del PDF de la resolucion que la cadena firma via RUBRICA (Inc 14, 7.2). Puro (sin RUBRICA): siempre registrado.
builder.Services.AddScoped<Gente360.Dominio.Expediente.AccionesPersonal.IGeneradorResolucionAccionPdf, Gente360.Infraestructura.AccionesPersonal.GeneradorResolucionAccionPdf>();
builder.Services.AddScoped<Gente360.Dominio.Reportes.IReportesConsulta, Gente360.Infraestructura.Reportes.ReportesConsulta>();
builder.Services.AddScoped<Gente360.Dominio.Reportes.IHistorialMovimientosConsulta, Gente360.Infraestructura.Reportes.HistorialMovimientosConsulta>();
builder.Services.AddScoped<Gente360.Dominio.Reportes.IGeneradorHistorialMovimientos, Gente360.Infraestructura.Reportes.GeneradorHistorialMovimientos>();
builder.Services.AddScoped<Gente360.Api.Endpoints.AnualidadesPlanilla>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.Anualidades.IReconocimientoAnualidadRepositorio, Gente360.Infraestructura.Expediente.ReconocimientoAnualidadRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Reportes.IExpedienteHistoricoConsulta, Gente360.Infraestructura.Reportes.ExpedienteHistoricoConsulta>();
builder.Services.AddScoped<Gente360.Dominio.Reportes.IGeneradorExpedienteHistoricoXls, Gente360.Infraestructura.Reportes.GeneradorExpedienteHistoricoXls>();
builder.Services.AddScoped<Gente360.Dominio.Reportes.IGeneradorExpedienteHistoricoPdf, Gente360.Infraestructura.Reportes.GeneradorExpedienteHistoricoPdf>();
builder.Services.AddScoped<Gente360.Dominio.ManualPuestos.IGeneradorHistorialManualPuestoPdf, Gente360.Infraestructura.ManualPuestos.GeneradorHistorialManualPuestoPdf>();
builder.Services.AddScoped<Gente360.Dominio.ManualPuestos.IGeneradorManualPuestoPdf, Gente360.Infraestructura.ManualPuestos.GeneradorManualPuestoPdf>();
builder.Services.AddScoped<Gente360.Dominio.ManualPuestos.ICierreAprobacionManual, Gente360.Infraestructura.ManualPuestos.CierreAprobacionManual>();
builder.Services.AddScoped<Gente360.Dominio.Equipo.IEquipoConsulta, Gente360.Infraestructura.Equipo.EquipoConsulta>();
builder.Services.AddScoped<Gente360.Dominio.Documentos.IDocumentoRepositorio,Gente360.Infraestructura.Documentos.DocumentoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Expediente.IExpedienteConsulta, Gente360.Infraestructura.Expediente.ExpedienteConsulta>();
builder.Services.AddScoped<Gente360.Dominio.Constancias.IConstanciaRepositorio, Gente360.Infraestructura.Constancias.ConstanciaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Firma.ISolicitudFirmaRepositorio, Gente360.Infraestructura.Firma.SolicitudFirmaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Constancias.ISolicitudConstanciaOficialRepositorio, Gente360.Infraestructura.Constancias.SolicitudConstanciaOficialRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Firma.IAlmacenDocumentoFirmado, Gente360.Infraestructura.Firma.AlmacenDocumentoFirmado>();
// Efectos de cierre (el callback de RUBRICA despacha por TipoFirma): constancia oficial (T6) y resolucion de accion (T9).
builder.Services.AddScoped<Gente360.Dominio.Firma.ICierreFirma, Gente360.Infraestructura.Constancias.CierreConstanciaOficial>();
builder.Services.AddScoped<Gente360.Dominio.Firma.ICierreFirma, Gente360.Infraestructura.AccionesPersonal.CierreResolucionAccion>();
builder.Services.AddScoped<Gente360.Dominio.Firma.ICierreFirma, Gente360.Infraestructura.AccionesPersonal.CierreResolucionAccionSalarial>();
builder.Services.AddScoped<Gente360.Dominio.Firma.ICierreFirma, Gente360.Infraestructura.ManualPuestos.CierreManualPuesto>();
builder.Services.AddScoped<Gente360.Dominio.Firma.ICierreFirma, Gente360.Infraestructura.Firma.CierreResolucionCarrera>();
builder.Services.AddScoped<Gente360.Dominio.Constancias.IVerificacionConstanciaRepositorio, Gente360.Infraestructura.Constancias.VerificacionConstanciaRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Constancias.IGeneradorConstanciaPdf, Gente360.Infraestructura.Constancias.GeneradorConstanciaPdf>();
builder.Services.AddScoped<Gente360.Dominio.Constancias.IGeneradorConstanciaCarreraPdf, Gente360.Infraestructura.Constancias.GeneradorConstanciaCarreraPdf>();
builder.Services.AddScoped<Gente360.Infraestructura.Constancias.ServicioConstancias>();
builder.Services.AddScoped<Gente360.Infraestructura.Constancias.ServicioConstanciaCarrera>();
builder.Services.AddScoped<Gente360.Dominio.Constancias.IServicioConstancias, Gente360.Infraestructura.Constancias.ServicioConstanciasConCarrera>();
builder.Services.AddOptions<Gente360.Infraestructura.Constancias.ConstanciasOpciones>()
    .Bind(builder.Configuration.GetSection(Gente360.Infraestructura.Constancias.ConstanciasOpciones.Seccion));
// Firma digital via RUBRICA: solo se registra si Rubrica:Habilitado=true (la clave va en user-secrets/entorno).
var rubricaOpc = builder.Configuration.GetSection(Gente360.Dominio.Firma.RubricaOpciones.Seccion)
    .Get<Gente360.Dominio.Firma.RubricaOpciones>() ?? new Gente360.Dominio.Firma.RubricaOpciones();
// Las opciones se ENLAZAN siempre (lectura diferida): el callback de entrada (RubricaCallbackEndpoints) las lee en
// cada peticion y responde 503 si no esta habilitado. El cliente SALIENTE (IClienteRubrica) solo se registra cuando
// esta habilitado, porque su BaseUrl se evalua al arrancar.
builder.Services.AddOptions<Gente360.Dominio.Firma.RubricaOpciones>()
    .Bind(builder.Configuration.GetSection(Gente360.Dominio.Firma.RubricaOpciones.Seccion));
if (rubricaOpc.Habilitado)
{
    builder.Services.AddHttpClient<Gente360.Dominio.Firma.IClienteRubrica, Gente360.Infraestructura.Firma.ClienteRubrica>(c =>
        c.BaseAddress = new Uri(rubricaOpc.BaseUrl.TrimEnd('/') + "/"))
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
}
// Reclutamiento y Seleccion (RS): las opciones se enlazan siempre; el cliente saliente solo si Habilitado.
var reclutamientoOpc = builder.Configuration.GetSection(Gente360.Dominio.Reclutamiento.ReclutamientoOpciones.Seccion)
    .Get<Gente360.Dominio.Reclutamiento.ReclutamientoOpciones>() ?? new Gente360.Dominio.Reclutamiento.ReclutamientoOpciones();
builder.Services.AddOptions<Gente360.Dominio.Reclutamiento.ReclutamientoOpciones>()
    .Bind(builder.Configuration.GetSection(Gente360.Dominio.Reclutamiento.ReclutamientoOpciones.Seccion));
if (reclutamientoOpc.Habilitado)
{
    builder.Services.AddHttpClient<Gente360.Dominio.Reclutamiento.IClienteReclutamiento, Gente360.Infraestructura.Reclutamiento.ClienteReclutamiento>()
        // El webhook consulta a RS de forma sincrona y debe responder en < 15 s (contrato 4.3).
        .ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(10))
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
}
// Almacen de objetos: local solo para desarrollo/pruebas; sustituir por S3/Azure Blob en despliegue.
builder.Services.AddScoped<Gente360.Dominio.Reclutamiento.ISincronizadorReclutamiento, Gente360.Infraestructura.Reclutamiento.SincronizadorReclutamiento>();
builder.Services.AddScoped<Gente360.Dominio.Reclutamiento.ISeleccionReclutamientoRepositorio, Gente360.Infraestructura.Reclutamiento.SeleccionReclutamientoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Reclutamiento.IEventoReclutamientoRepositorio, Gente360.Infraestructura.Reclutamiento.EventoReclutamientoRepositorio>();
builder.Services.AddScoped<Gente360.Dominio.Reclutamiento.IProcesadorSeleccion, Gente360.Infraestructura.Reclutamiento.ProcesadorSeleccion>();
builder.Services.AddSingleton<Gente360.Dominio.Documentos.IAlmacenObjetos, Gente360.Infraestructura.Documentos.AlmacenObjetosLocal>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IReloj, RelojCR>();

// Seguridad: actor, bitacora, autorizacion, SoD y emision de JWT.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IContextoUsuario, ContextoUsuarioHttp>();
builder.Services.AddScoped<IBitacoraServicio, BitacoraServicio>();
builder.Services.AddScoped<Gente360.Api.Seguridad.IVerificadorStepUp, Gente360.Api.Seguridad.VerificadorStepUp>();
builder.Services.AddScoped<Gente360.Infraestructura.Notificaciones.IEnvioClaveTemporal, Gente360.Infraestructura.Notificaciones.EnvioClaveTemporalSmtp>();
builder.Services.AddScoped<Gente360.Infraestructura.Clasificacion.ImportadorRelacionPuestos>();
builder.Services.AddScoped<IBitacoraConsulta, BitacoraConsulta>();
builder.Services.AddSingleton<IAutorizacion, AutorizacionServicio>();
builder.Services.AddScoped<ICustodiaAccesos, CustodiaAccesos>();
builder.Services.AddScoped<IAlcancePoblacion, Gente360.Infraestructura.Seguridad.AlcancePoblacion>();
builder.Services.AddScoped<IServicioAprobacionJerarquica, Gente360.Infraestructura.Seguridad.ServicioAprobacionJerarquica>();
builder.Services.AddSingleton<ISegregacionFunciones, SegregacionFunciones>();

// El secreto de firma NUNCA va en el repo: user-secrets (Jwt:Secreto) o variable de entorno Jwt__Secreto.
// Se lee de forma diferida (la ausencia falla cerrada al emitir/validar); en Produccion se exige al arrancar.
var jwtOpciones = builder.Services.AddOptions<JwtOpciones>().Bind(builder.Configuration.GetSection(JwtOpciones.Seccion));
if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
    jwtOpciones.Validate(o => o.Secreto?.Length >= JwtOpciones.LongitudMinimaSecreto,
        "Jwt:Secreto no configurado o demasiado corto.").ValidateOnStart();
builder.Services.AddScoped<JwtEmisor>();

// Cifrado en reposo del secreto TOTP (Data Protection). El key ring se persiste en DataProtection:Ruta
// (directorio fuera del repo); sin ruta solo se tolera en Development/Testing
// (llaves efimeras: los secretos cifrados se pierden al reiniciar).
// PRECONDICION DE DESPLIEGUE (docs/despliegue-preconditions.md): el key ring queda en XML EN CLARO, asi que el
// directorio debe tener ACL restringidas a la cuenta de servicio, respaldarse y ser estable entre reinicios/instancias.
var rutaLlaves = builder.Configuration["DataProtection:Ruta"];
var dp = builder.Services.AddDataProtection().SetApplicationName("Gente360");
if (!string.IsNullOrWhiteSpace(rutaLlaves))
{
    // Falla rapido (no en el primer uso de MFA) si la ruta no se puede crear o escribir.
    try
    {
        var dir = Directory.CreateDirectory(rutaLlaves);
        var prueba = Path.Combine(dir.FullName, $".escritura-{Guid.NewGuid():N}.tmp");
        File.WriteAllText(prueba, "ok");
        File.Delete(prueba);
        dp.PersistKeysToFileSystem(dir);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
    {
        throw new InvalidOperationException($"DataProtection:Ruta '{rutaLlaves}' no existe o no es escribible.", e);
    }
}
else if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
    throw new InvalidOperationException("Falta DataProtection:Ruta (directorio del key ring) fuera de Development/Testing.");
builder.Services.AddSingleton<IProtectorSecretos, ProtectorSecretos>();
builder.Services.AddSingleton<IProtectorCuentas, ProtectorCuentas>();

// Fuerza bruta: limite por IP del cliente en /auth (login y MFA). Auth:RateLimit:PorMinuto (default 60), leido por peticion.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AutenticacionEndpoints.PoliticaLimite, http =>
    {
        var limite = http.RequestServices.GetRequiredService<IConfiguration>().GetValue("Auth:RateLimit:PorMinuto", 60);
        return RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, limite), Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
            });
    });
    // Verificacion publica de constancias (anonima): limite por IP; Constancias:RateLimit:PorMinuto (default 30).
    o.AddPolicy(ConstanciasPublicasEndpoints.PoliticaLimite, http =>
    {
        var limite = http.RequestServices.GetRequiredService<IConfiguration>().GetValue("Constancias:RateLimit:PorMinuto", 30);
        return RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, limite), Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
            });
    });
    // MFA del usuario autenticado (/me/mfa): limite propio por IP; Auth:RateLimit:MfaPorMinuto (default 10).
    o.AddPolicy(MfaEnrolamientoEndpoints.PoliticaLimite, http =>
    {
        var limite = http.RequestServices.GetRequiredService<IConfiguration>().GetValue("Auth:RateLimit:MfaPorMinuto", 10);
        return RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, limite), Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
            });
    });
});

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<Microsoft.Extensions.Options.IOptions<JwtOpciones>>((o, jwt) =>
    {
        var j = jwt.Value;
        o.MapInboundClaims = false; // "sub" y "role" se conservan tal cual
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = j.Emisor,
            ValidateAudience = true, ValidAudience = j.Audiencia, // el reto MFA (otra audiencia) no sirve aqui
            ValidateIssuerSigningKey = true, IssuerSigningKey = JwtEmisor.Clave(j),
            ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = "sub", RoleClaimType = "role",
        };
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(InstitucionesEndpoints.PoliticaAdminPlataforma, p => p
        .RequireAuthenticatedUser()
        .RequireRole(InstitucionesEndpoints.RolAdminPlataforma)
        // Admin de plataforma = sin institucion_id.
        .RequireAssertion(ctx => ctx.User.FindFirst(ResolucionInstitucionMiddleware.Claim) is null));

var app = builder.Build();
if (reclutamientoOpc.Habilitado && reclutamientoOpc.InstitucionId <= 0)
    app.Logger.LogWarning("Reclutamiento:Habilitado=true pero Reclutamiento:InstitucionId no esta configurado (<=0): el webhook respondera 503 hasta que se fije.");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("frontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<ResolucionInstitucionMiddleware>();
app.UseMiddleware<CambioClaveObligatorioMiddleware>();
app.UseAuthorization();

app.MapGet("/salud", () => Results.Ok(new { estado = "ok" }));
app.MapAutenticacion();
app.MapInstituciones();
app.MapCatalogos();
app.MapCatalogoGradosAcademicos();
app.MapManualPuestosParametros();
app.MapCarreraConfiguracion();
app.MapCarreraReglas();
app.MapCarreraMigracion();
app.MapCarreraEvaluacionSalario();
app.MapCarreraReconocimientos();
app.MapCarreraNovedades();
app.MapCarreraConsulta();
app.MapCarreraSolicitudes();
app.MapCarreraEstudio();
app.MapCarreraSimulador();
app.MapCarreraResolucion();
app.MapCarreraRecursos();
app.MapManualPuestos();
app.MapManualPuestosAprobacion();
app.MapManualPuestosHistorial();
app.MapManualPuestosEstructura();
app.MapManualPuestosEstructuraSalarial();
app.MapManualPuestosResoluciones();
app.MapManualPuestosEspecifico();
app.MapOrganigrama();
app.MapParametrizacion();
app.MapInstitucionActual();
app.MapPermisosActual();
app.MapMfaEnrolamiento();
app.MapCuenta();
app.MapPersonas();
app.MapNombramientos();
app.MapJornadasNombramientos();
app.MapAtestados();
app.MapDiscapacidad();
app.MapDependientes();
app.MapDocumentosIngreso();
app.MapVacacionesConfig();
app.MapPermisosConfig();
app.MapIncapacidadesConfig();
app.MapAccionesPersonalConfig();
app.MapHorasExtraConfig();
app.MapAprobacionesConfig();
app.MapHorasExtra();
app.MapAccionesPersonal();
app.MapPermisos();
app.MapVacaciones();
app.MapExpedienteHistorico();
app.MapMovimientosPersona();
app.MapAnualidades();
app.MapVacacionesColectivas();
app.MapVacacionesBackfill();
app.MapMiExpediente();
app.MapMisVacaciones();
app.MapNotificaciones();
app.MapMisPermisos();
app.MapMisConstancias();
app.MapMisConstanciasOficiales();
app.MapConstanciasOficiales();
app.MapMisActualizaciones();
app.MapActualizaciones();
app.MapConstancias();
app.MapConstanciasPublicas();
app.MapRubricaCallback();
app.MapMisAtestados();
app.MapMisAsistencia();
app.MapAsistencia();
app.MapAsistenciaConfig();
app.MapAntiguedad();
app.MapIncapacidades();
app.MapReportes();
app.MapPlazas();
app.MapReclutamientoIntegracion();
app.MapReclutamiento();
app.MapReclutamientoWebhook();
app.MapEquipo();
app.MapDocumentos();
app.MapFotoPersona();
app.MapExpediente();
app.MapBitacora();
app.MapUsuarios();
app.MapRoles();
app.MapAccesosReservados();
app.MapPlanillas();
app.MapMiPlanilla();
app.MapPlanillasNormativa();
app.MapPlataformaUsuarios();

app.Run();

public partial class Program
{
    private static string RutaCredencialesEnRepo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "database", "seed")))
                return Path.Combine(d.FullName, "database", "seed", "credenciales-dev.local.txt");
        throw new InvalidOperationException("No se hall\u00f3 database/seed; defina Semilla:RutaCredenciales.");
    }
}
