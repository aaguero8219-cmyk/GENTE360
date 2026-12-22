using Gente360.Dominio.Reclutamiento;
using Gente360.Infraestructura.Persistencia;
using Microsoft.Extensions.Options;

namespace Gente360.Api.Reclutamiento;

/// <summary>
/// Worker de la integracion con Reclutamiento y Seleccion (RS). Dos cadencias: un POLL cada hora (respaldo: re-consulta las
/// selecciones pendientes en RS para recuperar un aviso/webhook perdido) y una SYNC NOCTURNA de catalogo (unidades y
/// plazas hacia RS) una vez al dia a partir de las <see cref="HoraSyncNocturna"/> (hora de Costa Rica).
///
/// Integracion de UNA sola institucion: el tenant es <see cref="ReclutamientoOpciones.InstitucionId"/> (configuracion), no
/// se recorren instituciones. Sin scope HTTP, se crea un scope por unidad de trabajo y se fija el tenant en el
/// <see cref="ContextoInstitucionPeticion"/> scoped ANTES de resolver cualquier repo/DbContext (igual que NotificacionesWorker).
/// Con <c>Habilitado=false</c> o <c>InstitucionId&lt;=0</c> no hace nada. Un fallo transitorio de RS se registra y espera al
/// siguiente tick.
/// </summary>
public sealed class ReclutamientoWorker(
    IServiceScopeFactory fabricaScopes,
    TimeProvider reloj,
    IOptions<ReclutamientoOpciones> opciones,
    IHostEnvironment entorno,
    ILogger<ReclutamientoWorker> log) : BackgroundService
{
    /// <summary>Hora (CR, 0-23) a partir de la cual corre la sync nocturna del dia.</summary>
    internal const int HoraSyncNocturna = 2;

    private static readonly TimeSpan DesplazamientoCR = TimeSpan.FromHours(-6);
    private readonly ReclutamientoOpciones _opc = opciones.Value;
    private DateOnly? _ultimaSync;

    private bool Activo => _opc.Habilitado && _opc.InstitucionId > 0;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // En pruebas el loop NO corre: los tests invocan los metodos internos directamente.
        if (entorno.IsEnvironment("Testing")) return;
        if (!Activo)
        {
            log.LogInformation("Worker de Reclutamiento inactivo (Habilitado={Habilitado}, InstitucionId={Inst}).",
                _opc.Habilitado, _opc.InstitucionId);
            return;
        }

        using var temporizador = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            await PasarPendientesSeguroAsync(ct);
            await PasarSyncSiCorrespondeAsync(ct);
        }
        while (await EsperarSiguienteTickAsync(temporizador, ct));
    }

    private async Task PasarPendientesSeguroAsync(CancellationToken ct)
    {
        try { await PasarPendientesAsync(ct); }
        catch (OperationCanceledException) { /* apagado */ }
        catch (Exception ex) { log.LogError(ex, "Fallo el poll de selecciones pendientes de Reclutamiento."); }
    }

    private async Task PasarSyncSiCorrespondeAsync(CancellationToken ct)
    {
        var ahoraCR = reloj.GetUtcNow().ToOffset(DesplazamientoCR);
        var hoyCR = DateOnly.FromDateTime(ahoraCR.DateTime);
        if (ahoraCR.Hour < HoraSyncNocturna || _ultimaSync == hoyCR) return;

        _ultimaSync = hoyCR; // a lo sumo una vez por dia calendario
        try { await PasarSyncNocturnaAsync(ct); }
        catch (OperationCanceledException) { /* apagado */ }
        catch (Exception ex) { log.LogError(ex, "Fallo la sync nocturna de Reclutamiento."); }
    }

    private static async Task<bool> EsperarSiguienteTickAsync(PeriodicTimer temporizador, CancellationToken ct)
    {
        try { return await temporizador.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    /// <summary>
    /// Poll de respaldo: consulta las selecciones pendientes en RS y por cada una obtiene el detalle (DTO + JSON crudo) y lo
    /// procesa con el MISMO intake idempotente del webhook. El error de un elemento no aborta el resto.
    /// </summary>
    internal async Task PasarPendientesAsync(CancellationToken ct)
    {
        if (!Activo) return;
        var inst = _opc.InstitucionId;

        using var scope = fabricaScopes.CreateScope();
        FijarTenant(scope, inst); // ANTES de resolver repos/servicios del scope
        var cliente = scope.ServiceProvider.GetRequiredService<IClienteReclutamiento>();
        var procesador = scope.ServiceProvider.GetRequiredService<IProcesadorSeleccion>();

        IReadOnlyList<SeleccionadoRs> pendientes;
        try { pendientes = await cliente.SeleccionadosPendientesAsync(null, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "No se pudo consultar las selecciones pendientes de Reclutamiento; se reintenta en el siguiente tick.");
            return;
        }

        int ok = 0, fallidas = 0;
        foreach (var p in pendientes)
        {
            if (ct.IsCancellationRequested) break;
            if (string.IsNullOrWhiteSpace(p.Concurso)) { fallidas++; continue; }
            try
            {
                var (dto, json) = await cliente.SeleccionadoAsync(p.Concurso, ct);
                await procesador.ProcesarAsync(p.Concurso, inst, dto, json, ct);
                ok++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                fallidas++;
                log.LogError(ex, "Fallo al procesar la seleccion pendiente {Concurso} de Reclutamiento.", p.Concurso);
            }
        }
        log.LogInformation("Poll de Reclutamiento: {Total} pendientes, {Ok} procesadas, {Fallidas} con error.",
            pendientes.Count, ok, fallidas);
    }

    /// <summary>Sync nocturna: empuja unidades y plazas de la institucion configurada hacia RS y registra el resultado.</summary>
    internal async Task PasarSyncNocturnaAsync(CancellationToken ct)
    {
        if (!Activo) return;

        using var scope = fabricaScopes.CreateScope();
        FijarTenant(scope, _opc.InstitucionId);
        var sincronizador = scope.ServiceProvider.GetRequiredService<ISincronizadorReclutamiento>();

        ResultadoSync r;
        try { r = await sincronizador.SincronizarTodoAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Fallo la sync nocturna de catalogo hacia Reclutamiento; se reintenta al dia siguiente.");
            return;
        }

        if (r.Error is not null || r.Rechazados.Count > 0)
            log.LogWarning("Sync nocturna de Reclutamiento: {Unidades} unidades, {Plazas} plazas, {Rechazados} rechazados, error: {Error}.",
                r.Unidades, r.Plazas, r.Rechazados.Count, r.Error);
        else
            log.LogInformation("Sync nocturna de Reclutamiento: {Unidades} unidades, {Plazas} plazas.", r.Unidades, r.Plazas);
    }

    private static void FijarTenant(IServiceScope scope, long inst) =>
        scope.ServiceProvider.GetRequiredService<ContextoInstitucionPeticion>().Establecer(inst);
}
