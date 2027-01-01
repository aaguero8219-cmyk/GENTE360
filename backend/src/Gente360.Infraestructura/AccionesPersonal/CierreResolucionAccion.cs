using Gente360.Dominio.Expediente.AccionesPersonal;
using Gente360.Dominio.Firma;

namespace Gente360.Infraestructura.AccionesPersonal;

/// <summary>
/// Efecto de cierre de la RESOLUCION DE ACCION DE PERSONAL cuando RUBRICA entrega el paquete (callback, T4). El callback ya
/// archivo el PDF firmado como Documento y marco la SolicitudFirma; aqui solo se mueve la accion (7.2 + 12.1):
/// Completada -> liga la resolucion firmada y aplica el nombramiento (exito: <c>Aprobada</c> + <c>NombramientoResultanteId</c>,
/// notifica <c>accion_personal_resuelta</c>; conflicto: <c>FirmadaPendienteAplicar</c> conservando la firma y avisando a RH,
/// sin 500 ni estado colgado); No completada -> <c>Rechazada</c> con motivo automatico, notifica <c>firma_no_completada</c> y
/// permite re-proponer. Actor = sistema (el callback no trae JWT). <c>s.EntidadId</c> es la accion ligada al crear el paquete.
/// </summary>
public sealed class CierreResolucionAccion(ISolicitudAccionPersonalRepositorio repo) : ICierreFirma
{
    public TipoFirma Tipo => TipoFirma.ResolucionAccion;

    public async Task CerrarCompletadaAsync(long inst, SolicitudFirma s, long documentoFirmadoId, CancellationToken ct = default)
    {
        // El repo nunca lanza por un conflicto de aplicacion: lo refleja en el resultado dejando la accion pendiente de aplicar.
        // El guard de estado (solo EnFirma) garantiza la idempotencia junto con el guard del callback/MarcarFirmada.
        await repo.CerrarFirmaCompletadaAsync(inst, s.EntidadId, documentoFirmadoId, ct);
    }

    public async Task CerrarNoCompletadaAsync(long inst, SolicitudFirma s, CancellationToken ct = default) =>
        await repo.CerrarFirmaNoCompletadaAsync(inst, s.EntidadId, ct);
}

/// <summary>
/// Cierre de la RESOLUCION SALARIAL de una accion de escala (Inc 38). Delega igual que <see cref="CierreResolucionAccion"/>:
/// el repositorio detecta la clase salarial y aplica el salario reconocido (y el traslado a Global) en una sola transaccion, sin
/// usuario (<c>aplicado_por</c> nulo); un conflicto (incluido un ultimo firmante sin usuario) deja <c>FirmadaPendienteAplicar</c>.
/// </summary>
public sealed class CierreResolucionAccionSalarial(ISolicitudAccionPersonalRepositorio repo) : ICierreFirma
{
    public TipoFirma Tipo => TipoFirma.ResolucionAccionSalarial;

    public async Task CerrarCompletadaAsync(long inst, SolicitudFirma s, long documentoFirmadoId, CancellationToken ct = default) =>
        await repo.CerrarFirmaCompletadaAsync(inst, s.EntidadId, documentoFirmadoId, ct);

    public async Task CerrarNoCompletadaAsync(long inst, SolicitudFirma s, CancellationToken ct = default) =>
        await repo.CerrarFirmaNoCompletadaAsync(inst, s.EntidadId, ct);
}
