namespace Gente360.Dominio.Firma;

/// <summary>
/// Efecto de cierre PROPIO de cada flujo cuando RUBRICA entrega el resultado de un paquete (callback de entrega).
/// El callback resuelve el handler por <see cref="Tipo"/>: la constancia oficial (T6) y la resolucion de accion de
/// personal (T9) registran el suyo. El callback ya guardo el PDF firmado como Documento y marco la SolicitudFirma
/// antes de invocar esto; aqui vive solo lo especifico del tramite (pasar la solicitud a Firmada/Resuelta, aplicar
/// el nombramiento, notificar, etc.). Actor = sistema (sin usuario): el callback no trae JWT.
/// </summary>
public interface ICierreFirma
{
    /// <summary>Tipo de firma que este handler cierra; el callback despacha por este valor.</summary>
    TipoFirma Tipo { get; }

    /// <summary>El paquete cerro Completada (todos firmaron): el PDF firmado ya quedo en el expediente.</summary>
    Task CerrarCompletadaAsync(long inst, SolicitudFirma s, long documentoFirmadoId, CancellationToken ct = default);

    /// <summary>El paquete cerro sin firmarse (vencido/cancelado): no hay PDF firmado.</summary>
    Task CerrarNoCompletadaAsync(long inst, SolicitudFirma s, CancellationToken ct = default);
}
