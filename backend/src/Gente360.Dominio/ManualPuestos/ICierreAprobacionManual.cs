namespace Gente360.Dominio.ManualPuestos;

/// <summary>Resultado de la consolidacion de una aprobacion del Manual de Puestos.</summary>
public enum ResultadoCierreManual { Cerrada, EstadoInvalido, Concurrencia, NoExiste }

public sealed record CierreManualResultado(ResultadoCierreManual Resultado, EstadoDescripcionPuesto? EstadoActual);

/// <summary>
/// Consolidacion AUTORITATIVA de la aprobacion de una version del Manual de Puestos (RQ 08-08/08-09): la comparten la rama
/// step-up (desde Pendiente) y el cierre del callback de RUBRICA (desde EnFirma), para que el efecto sea identico:
/// reclamo atomico del estado de origen, inhabilitar la Vigente anterior, pasar a Vigente, escribir el historial con su diff y
/// registrar la bitacora <c>manual_puesto_aprobado</c> (que dispara el correo). Idempotente: solo una llamada cierra.
/// </summary>
public interface ICierreAprobacionManual
{
    /// <param name="desde">Estado esperado de la version (Pendiente en step-up, EnFirma en RUBRICA).</param>
    /// <param name="actorUsuarioId">Quien aprueba; null = tomar quien inicio la firma (AprobadoPor) o, en su defecto, el redactor.</param>
    Task<CierreManualResultado> AprobarAsync(long inst, long id, EstadoDescripcionPuesto desde, long? actorUsuarioId, CancellationToken ct = default);
}
