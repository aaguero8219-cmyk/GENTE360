using Gente360.Infraestructura.Planillas.Motor;

namespace Gente360.Api.Planillas;

/// <summary>
/// Worker de corridas de precalculo (Inc 35, spec 8.1). Loop delgado: cada 10 s pide al <see cref="ProcesadorCorrida"/> la siguiente
/// corrida y la procesa; mientras devuelva true sigue sin esperar. El procesador fija la institucion de cada scope (RLS) y guarda persona
/// por persona: si el proceso se detiene, la corrida queda EnProceso y se reanuda en la siguiente pasada. En Testing el loop no corre (las
/// pruebas invocan el procesador directamente).
/// </summary>
public sealed class CorridasWorker(ProcesadorCorrida procesador, IHostEnvironment entorno, ILogger<CorridasWorker> log) : BackgroundService
{
    /// <summary>Version del motor que se guarda en cada corrida.</summary>
    public const string VersionMotor = "35.1";

    private static readonly TimeSpan Intervalo = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (entorno.IsEnvironment("Testing")) return;

        using var temporizador = new PeriodicTimer(Intervalo);
        do
        {
            try
            {
                while (await procesador.ProcesarSiguienteAsync(ct)) { }
            }
            catch (OperationCanceledException) { /* apagado */ }
            catch (Exception ex) { log.LogError(ex, "Fallo la pasada del worker de corridas de planilla."); }
        }
        while (await EsperarAsync(temporizador, ct));
    }

    private static async Task<bool> EsperarAsync(PeriodicTimer temporizador, CancellationToken ct)
    {
        try { return await temporizador.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
