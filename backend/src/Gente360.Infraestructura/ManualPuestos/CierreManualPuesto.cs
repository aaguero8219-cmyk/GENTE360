using Gente360.Dominio.Firma;
using Gente360.Dominio.ManualPuestos;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.ManualPuestos;

/// <summary>
/// Efecto de cierre de la firma digital del MANUAL DE PUESTOS cuando RUBRICA entrega el paquete (callback). El callback ya archivo
/// el PDF firmado y marco la SolicitudFirma; aqui: Completada -> consolida la aprobacion (EnFirma -> Vigente, mismo cierre que
/// step-up, idempotente); No completada -> la version vuelve a Pendiente para reintentar (bitacora, la Vigente no se toca).
/// Actor = sistema (el callback no trae JWT). <c>s.EntidadId</c> es la DescripcionPuesto ligada al crear el paquete.
/// </summary>
public sealed class CierreManualPuesto(ICierreAprobacionManual cierre, Gente360DbContext db, IBitacoraServicio bitacora) : ICierreFirma
{
    public TipoFirma Tipo => TipoFirma.ManualPuesto;

    public async Task CerrarCompletadaAsync(long inst, SolicitudFirma s, long documentoFirmadoId, CancellationToken ct = default) =>
        await cierre.AprobarAsync(inst, s.EntidadId, EstadoDescripcionPuesto.EnFirma, null, ct);

    public async Task CerrarNoCompletadaAsync(long inst, SolicitudFirma s, CancellationToken ct = default)
    {
        var filas = await db.DescripcionesPuesto.Where(x => x.Id == s.EntidadId && x.InstitucionId == inst && x.Estado == EstadoDescripcionPuesto.EnFirma)
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.Estado, EstadoDescripcionPuesto.Pendiente), ct);
        if (filas == 1)
            await bitacora.Registrar("manual_puesto_firma_no_completada", "descripcion_puesto", s.EntidadId.ToString(), $"referencia={s.ReferenciaExterna}", ct);
    }
}
