using System.Text.Json;
using Gente360.Dominio.Instituciones;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Notificaciones;
using Gente360.Infraestructura.Notificaciones.Canales;
using Gente360.Infraestructura.Persistencia;
using Gente360.Infraestructura.Planillas;
using Gente360.Infraestructura.Planillas.Escala;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using IGeneradorNotificaciones = Gente360.Dominio.Notificaciones.IGeneradorNotificaciones;
using IRepositorioInstituciones = Gente360.Dominio.Notificaciones.IRepositorioInstituciones;

namespace Gente360.Api.Notificaciones;

/// <summary>
/// Worker transversal de notificaciones (spec Inc 12, seccion 7). Es un loop DELGADO: la logica vive en los
/// generadores y el procesador (tareas 3-6), probados aparte. Dos cadencias: un pase de EVENTOS cada
/// <see cref="NotificacionesOpciones.MinutosEventos"/> minutos y un pase DIARIO (vencimientos + digest) una vez al dia
/// al llegar la hora <see cref="NotificacionesOpciones.HoraDigest"/> (hora de Costa Rica), via <see cref="TimeProvider"/>.
///
/// AISLAMIENTO MULTIINSTITUCION (critico): el BackgroundService no tiene scope HTTP ni tenant. Por institucion y por
/// tick se crea un <see cref="IServiceScope"/> nuevo y se fija el tenant en el <see cref="ContextoInstitucionPeticion"/>
/// scoped (el MISMO objeto que resuelve IContextoInstitucion) ANTES de resolver cualquier DbContext/generador/procesador,
/// de modo que la primera apertura de conexion del scope ejecute set_config('app.institucion_id', inst) (RLS = inst). Se
/// REUSA el contexto de peticion (no se crea un ContextoInstitucionWorker) porque el registro DI de este proyecto resuelve
/// IContextoInstitucion -&gt; ContextoInstitucionPeticion scoped, asi que fijarlo en el scope del worker basta.
///
/// Resiliencia: el trabajo de cada institucion va en try/catch (log y continuar): una que falle NO detiene a las demas.
/// </summary>
public sealed class NotificacionesWorker(
    IServiceScopeFactory fabricaScopes,
    TimeProvider reloj,
    IOptions<NotificacionesOpciones> opciones,
    IHostEnvironment entorno,
    ILogger<NotificacionesWorker> log) : BackgroundService
{
    // America/Costa_Rica = UTC-6 todo el ano; desplazamiento fijo (no depende de la base de zonas del SO), igual que RelojCR.
    private static readonly TimeSpan DesplazamientoCR = TimeSpan.FromHours(-6);

    // Lote maximo de entregas a procesar por institucion y por pase (acota la carga; no es el tope de reintentos).
    private const int LoteEntregas = 200;

    private readonly NotificacionesOpciones _opc = opciones.Value;

    // Ultimo dia (en hora CR) en que ya corrio el pase diario. Evita repetirlo el mismo dia; el worker es singleton,
    // asi que el estado persiste entre ticks. Al reiniciar se reevalua (los generadores son idempotentes).
    private DateOnly? _ultimoDiario;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // En pruebas el loop NO corre: los tests invocan EjecutarEventosAsync/EjecutarDiarioAsync directamente.
        if (entorno.IsEnvironment("Testing")) return;

        var periodo = TimeSpan.FromMinutes(Math.Max(1, _opc.MinutosEventos));
        using var temporizador = new PeriodicTimer(periodo);
        do
        {
            await PasarEventosSeguroAsync(ct);
            await PasarDiarioSiCorrespondeAsync(ct);
        }
        while (await EsperarSiguienteTickAsync(temporizador, ct));
    }

    private async Task PasarEventosSeguroAsync(CancellationToken ct)
    {
        try { await EjecutarEventosAsync(ct); }
        catch (OperationCanceledException) { /* apagado: salir silenciosamente */ }
        catch (Exception ex) { log.LogError(ex, "Fallo el pase de eventos del worker de notificaciones."); }
    }

    private async Task PasarDiarioSiCorrespondeAsync(CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var ahoraCR = ahora.ToOffset(DesplazamientoCR);
        var hoyCR = DateOnly.FromDateTime(ahoraCR.DateTime);
        if (ahoraCR.Hour < _opc.HoraDigest || _ultimoDiario == hoyCR) return;

        _ultimoDiario = hoyCR; // marcar antes de correr: se dispara a lo sumo una vez por dia calendario
        try { await EjecutarDiarioAsync(hoyCR, ahora, ct); }
        catch (OperationCanceledException) { /* apagado */ }
        catch (Exception ex) { log.LogError(ex, "Fallo el pase diario del worker de notificaciones."); }
    }

    private static async Task<bool> EsperarSiguienteTickAsync(PeriodicTimer temporizador, CancellationToken ct)
    {
        try { return await temporizador.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    /// <summary>
    /// Pase de EVENTOS: por cada institucion activa, scope nuevo + tenant fijado, genera notificaciones desde la bitacora
    /// y procesa la cola de entrega. El "ahora" sale del TimeProvider (nunca DateTime.Now).
    /// </summary>
    internal async Task EjecutarEventosAsync(CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        foreach (var inst in await IdsInstitucionesAsync(ct))
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                using var scope = fabricaScopes.CreateScope();
                FijarTenant(scope, inst); // ANTES de resolver cualquier DbContext/servicio del scope
                var generador = scope.ServiceProvider.GetRequiredService<IGeneradorNotificaciones>();
                var procesador = scope.ServiceProvider.GetRequiredService<ProcesadorEntregas>();

                await generador.GenerarEventosAsync(inst, ahora, ct);
                await GenerarAsistenciaAsync(scope, inst, ahora, ct);
                await procesador.ProcesarEntregasAsync(inst, LoteEntregas, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Fallo el pase de eventos de la institucion {Inst}.", inst);
            }
        }
    }

    /// <summary>
    /// Detector de asistencia del dia (avisos al funcionario). Aislado en su propio try/catch: si falla NO debe impedir
    /// el procesamiento de la cola de entrega. El generador es opcional en el contenedor (GetService).
    /// </summary>
    private async Task GenerarAsistenciaAsync(IServiceScope scope, long inst, DateTimeOffset ahora, CancellationToken ct)
    {
        var generador = scope.ServiceProvider.GetService<GeneradorAsistencia>();
        if (generador is null) return;
        try
        {
            var hoyCR = DateOnly.FromDateTime(ahora.ToOffset(DesplazamientoCR).DateTime);
            await generador.GenerarEventosAsync(inst, hoyCR, ahora, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Fallo el detector de asistencia de la institucion {Inst}.", inst);
        }
    }

    /// <summary>
    /// Pase diario de asistencia: procesa el dia recien cerrado + relleno acotado de dias sin snapshot y emite el resumen
    /// agrupado a cada jefatura. Aislado en su propio try/catch para no impedir la cola de entrega.
    /// </summary>
    private async Task GenerarResumenAsistenciaAsync(IServiceScope scope, long inst, DateOnly hoy, DateTimeOffset ahora, CancellationToken ct)
    {
        var generador = scope.ServiceProvider.GetService<GeneradorAsistencia>();
        if (generador is null) return;
        try { await generador.GenerarResumenJefaturaAsync(inst, hoy, ahora, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Fallo el resumen diario de asistencia de la institucion {Inst}.", inst);
        }
    }

    /// <summary>
    /// Pase DIARIO: por cada institucion activa, scope nuevo + tenant fijado, genera vencimientos + digest y procesa la
    /// cola de entrega. <paramref name="hoy"/> y <paramref name="ahora"/> se reciben (falseables) para poder probarlo.
    /// </summary>
    internal async Task EjecutarDiarioAsync(DateOnly hoy, DateTimeOffset ahora, CancellationToken ct)
    {
        foreach (var inst in await IdsInstitucionesAsync(ct))
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                using var scope = fabricaScopes.CreateScope();
                FijarTenant(scope, inst); // ANTES de resolver cualquier DbContext/servicio del scope
                var vencimientos = scope.ServiceProvider.GetRequiredService<GeneradorVencimientos>();
                var digest = scope.ServiceProvider.GetRequiredService<GeneradorDigest>();
                var procesador = scope.ServiceProvider.GetRequiredService<ProcesadorEntregas>();

                await vencimientos.GenerarVencimientosAsync(inst, hoy, ct);
                var venCarrera = scope.ServiceProvider.GetService<GeneradorVencimientosCarrera>();
                if (venCarrera is not null) await venCarrera.GenerarAsync(inst, hoy, ct);
                await digest.GenerarDigestAsync(inst, hoy, ahora, ct);
                await GenerarResumenAsistenciaAsync(scope, inst, hoy, ahora, ct);
                await GenerarNormativaPlanillasAsync(scope, inst, ct);
                await SincronizarNovedadesPlanillaAsync(scope, inst, ct);
                await GenerarCortePlanillasAsync(scope, inst, ct);
                await CopiarEscalaCatalogoAsync(scope, inst, hoy, ct);
                await procesador.ProcesarEntregasAsync(inst, LoteEntregas, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Fallo el pase diario de la institucion {Inst}.", inst);
            }

            await CerrarVencimientosCarreraAsync(inst, hoy, ct);
        }
    }

    /// <summary>
    /// Inc 28: normativa nacional de planillas (solo si la institucion tiene planillas activo; hoy = IReloj). Va en su
    /// propio try/catch: si falla (al resolverse o al generar), se registra y el pase sigue, de modo que las entregas de
    /// la institucion (vencimientos, digest, eventos pendientes) se procesan igual.
    /// </summary>
    private async Task GenerarNormativaPlanillasAsync(IServiceScope scope, long inst, CancellationToken ct)
    {
        try
        {
            var normativa = scope.ServiceProvider.GetRequiredService<GeneradorNormativaPlanillas>();
            await normativa.GenerarAsync(inst, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Fallo la normativa de planillas de la institucion {Inst}.", inst);
        }
    }

    /// <summary>
    /// Inc 33.2 (R13): sincroniza a planilla las novedades de Gente 360 (nombramientos, ceses y carrera), solo si la institucion
    /// tiene planillas activo. Va en su propio try/catch, como la normativa: si falla, se registra y el pase sigue. La bitacora
    /// (sin usuario) se escribe solo si la corrida cambio algo, con conteos y nunca montos.
    /// </summary>
    private async Task SincronizarNovedadesPlanillaAsync(IServiceScope scope, long inst, CancellationToken ct)
    {
        try
        {
            var sincronizador = scope.ServiceProvider.GetService<SincronizadorNovedadesPlanilla>();
            if (sincronizador is null) return;
            var gente = scope.ServiceProvider.GetRequiredService<Gente360DbContext>();
            var modulos = await gente.Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.ModulosJson).FirstOrDefaultAsync(ct);
            if (!ModulosInstitucion.Activo(modulos, ModulosInstitucion.Planillas)) return;

            var r = await sincronizador.SincronizarAsync(inst, ct);
            var bitacora = scope.ServiceProvider.GetService<IBitacoraServicio>();
            if (bitacora is not null && r.Nuevas + r.Versionadas + r.ConError > 0)
                await bitacora.Registrar("novedades_sincronizadas", "novedad_planilla", null, JsonSerializer.Serialize(r), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Fallo la sincronizacion de novedades de planilla de la institucion {Inst}.", inst);
        }
    }

    /// <summary>
    /// Inc 32: copia al catalogo de categorias salariales los montos de la escala aprobada vigente, solo si la institucion tiene
    /// planillas activo. Va en su propio try/catch: si falla, se registra y el pase sigue. Correrlo de nuevo no duplica bitacora.
    /// </summary>
    private async Task CopiarEscalaCatalogoAsync(IServiceScope scope, long inst, DateOnly hoy, CancellationToken ct)
    {
        try
        {
            var copiador = scope.ServiceProvider.GetService<CopiadorEscalaCatalogo>();
            if (copiador is null) return;
            var gente = scope.ServiceProvider.GetRequiredService<Gente360DbContext>();
            var modulos = await gente.Instituciones.AsNoTracking().Where(i => i.Id == inst).Select(i => i.ModulosJson).FirstOrDefaultAsync(ct);
            if (!ModulosInstitucion.Activo(modulos, ModulosInstitucion.Planillas)) return;
            await copiador.CopiarVigenteAsync(inst, hoy, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Fallo la copia de la escala salarial al catalogo de la institucion {Inst}.", inst);
        }
    }

    /// <summary>
    /// Inc 33.2: aviso de corte de novedades proximo (dos dias antes, si hay pendientes). El generador ya omite las instituciones sin
    /// planillas activo. Va en su propio try/catch: si falla, se registra y el pase sigue.
    /// </summary>
    private async Task GenerarCortePlanillasAsync(IServiceScope scope, long inst, CancellationToken ct)
    {
        try
        {
            var corte = scope.ServiceProvider.GetService<GeneradorCortePlanillas>();
            if (corte is null) return;
            await corte.GenerarAsync(inst, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Fallo el aviso de corte de planilla de la institucion {Inst}.", inst);
        }
    }

    /// <summary>
    /// Cierre diario de vencimientos de carrera profesional (Inc 27) de UNA institucion: scope propio con tenant fijado y
    /// try/catch aparte, de modo que una falla aqui no afecte al digest ni a las demas instituciones (y viceversa).
    /// Idempotente: si un dia no corrio, el siguiente cierra lo pendiente con la fecha efectiva correcta.
    /// </summary>
    private async Task CerrarVencimientosCarreraAsync(long inst, DateOnly hoy, CancellationToken ct)
    {
        try
        {
            using var scope = fabricaScopes.CreateScope();
            FijarTenant(scope, inst);
            var cierre = scope.ServiceProvider.GetService<ICierreVencimientosCarrera>();
            if (cierre is null) return;
            await cierre.EjecutarAsync(inst, hoy, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Fallo el cierre de vencimientos de carrera de la institucion {Inst}.", inst);
        }
    }

    /// <summary>
    /// Enumera las instituciones en un scope SIN tenant fijado: el catalogo global <c>institucion</c> no lleva RLS, asi
    /// que la lectura minima de ids corre con app.institucion_id reseteado (ninguna fuga: el DML por-institucion viene
    /// despues, cada uno en su propio scope con su tenant).
    /// </summary>
    private async Task<IReadOnlyList<long>> IdsInstitucionesAsync(CancellationToken ct)
    {
        using var scope = fabricaScopes.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IRepositorioInstituciones>();
        return await repo.IdsActivasAsync(ct);
    }

    /// <summary>
    /// Fija el tenant del scope. El <see cref="ContextoInstitucionPeticion"/> scoped es el MISMO objeto que resuelve
    /// IContextoInstitucion, de modo que el InstitucionConnectionInterceptor leera este valor en la PRIMERA apertura de
    /// conexion del scope. Debe llamarse ANTES de resolver el DbContext/generadores/procesador: eso es lo que garantiza
    /// RLS = inst en un scope no-HTTP.
    /// </summary>
    private static void FijarTenant(IServiceScope scope, long inst) =>
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
}
