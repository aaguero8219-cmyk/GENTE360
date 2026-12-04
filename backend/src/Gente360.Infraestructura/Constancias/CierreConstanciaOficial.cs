using Gente360.Dominio.Comun;
using Gente360.Dominio.Constancias;
using Gente360.Dominio.Firma;

namespace Gente360.Infraestructura.Constancias;

/// <summary>
/// Efecto de cierre de la CONSTANCIA OFICIAL cuando RUBRICA entrega el paquete (callback, T4). El callback ya archivo
/// el PDF firmado como Documento y marco la SolicitudFirma; aqui solo se mueve la solicitud de constancia:
/// Completada -> Firmada (liga el Documento y la fecha de firma, notifica <c>constancia_oficial_firmada</c> al
/// funcionario via bitacora); No completada -> rastro + vuelta a pendiente (<c>constancia_oficial_firma_no_completada</c>,
/// notifica <c>firma_no_completada</c>). Actor = sistema (el callback no trae JWT). <c>s.EntidadId</c> es la
/// SolicitudConstanciaOficial ligada al crear el paquete.
/// </summary>
public sealed class CierreConstanciaOficial(ISolicitudConstanciaOficialRepositorio repo, IReloj reloj) : ICierreFirma
{
    public TipoFirma Tipo => TipoFirma.ConstanciaOficial;

    public async Task CerrarCompletadaAsync(long inst, SolicitudFirma s, long documentoFirmadoId, CancellationToken ct = default)
    {
        var fechaFirma = new DateTimeOffset(reloj.HoyCR().ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        // Si no estaba EnFirma (reintento concurrente ya cerrado), MarcarFirmada devuelve false y no hay doble efecto.
        await repo.MarcarFirmadaAsync(inst, s.EntidadId, documentoFirmadoId, fechaFirma, ct);
    }

    public Task CerrarNoCompletadaAsync(long inst, SolicitudFirma s, CancellationToken ct = default) =>
        repo.RegistrarFirmaNoCompletadaAsync(inst, s.EntidadId, ct);
}
