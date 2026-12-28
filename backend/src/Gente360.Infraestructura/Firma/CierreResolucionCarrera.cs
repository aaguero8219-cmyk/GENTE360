using Gente360.Dominio.Carrera;
using Gente360.Dominio.Firma;
using Gente360.Dominio.Seguridad;
using Gente360.Infraestructura.Carrera;
using Gente360.Infraestructura.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace Gente360.Infraestructura.Firma;

/// <summary>
/// Efecto de cierre de la firma digital de la RESOLUCION DE CARRERA PROFESIONAL cuando RUBRICA entrega el paquete (callback). El callback ya archivo el
/// PDF firmado en el expediente del beneficiario y marco la SolicitudFirma; aqui: Completada -> consolida EN UNA TRANSACCION los reconocimientos (cada atestado con
/// su rige), las novedades Alta y el saldo, y la solicitud pasa EnFirma -> Resuelta (idempotente: el reclamo de estado solo pasa una vez); No completada -> vuelve a
/// EnEstudio para reintentar. Actor = sistema (el callback no trae JWT). <c>s.EntidadId</c> es la SolicitudCarrera ligada al crear el paquete.
/// NUNCA lanza: el callback ya cerro la SolicitudFirma y un 500 no reaplicaria nada (RUBRICA reintenta contra una firma ya cerrada). Si la consolidacion no se puede
/// aplicar (p. ej. otro proceso reconocio un atestado), no queda NADA a medias: la solicitud sigue EnFirma con el documento firmado ligado y queda aviso en bitacora para RH.
/// </summary>
public sealed class CierreResolucionCarrera(IResolucionCarrera resolucion, Gente360DbContext db, IBitacoraServicio bitacora) : ICierreFirma
{
    public TipoFirma Tipo => TipoFirma.ResolucionCarrera;

    public async Task CerrarCompletadaAsync(long inst, SolicitudFirma s, long documentoFirmadoId, CancellationToken ct = default)
    {
        string? fallo;
        try
        {
            var r = await resolucion.ConsolidarAsync(inst, s.EntidadId, [EstadoSolicitud.EnFirma], null, s.Id, documentoFirmadoId, "firma", ct);
            fallo = r.Resultado switch
            {
                ResultadoConsolidacion.Resuelta or ResultadoConsolidacion.EstadoInvalido => null, // EstadoInvalido: ya estaba resuelta (entrega repetida)
                _ => r.Resultado.ToString(),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            fallo = "Error:" + ex.GetType().Name;
            db.ChangeTracker.Clear();
        }
        if (fallo is null) return;
        // Conserva la firma: el documento firmado queda ligado a la solicitud aunque la consolidacion no se aplique.
        await db.Solicitudes.Where(x => x.Id == s.EntidadId && x.InstitucionId == inst && x.Estado == EstadoSolicitud.EnFirma)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.FirmaId, s.Id).SetProperty(x => x.DocumentoResolucionId, documentoFirmadoId), ct);
        await bitacora.Registrar("carrera_resolucion_firmada_sin_aplicar", "solicitud_carrera", s.EntidadId.ToString(), $"referencia={s.ReferenciaExterna}", $"motivo={fallo}", ct);
    }

    public async Task CerrarNoCompletadaAsync(long inst, SolicitudFirma s, CancellationToken ct = default)
    {
        var filas = await db.Solicitudes.Where(x => x.Id == s.EntidadId && x.InstitucionId == inst && x.Estado == EstadoSolicitud.EnFirma)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Estado, EstadoSolicitud.EnEstudio).SetProperty(x => x.FirmaId, (long?)null).SetProperty(x => x.MetodoResolucion, (string?)null), ct);
        if (filas == 1)
            await bitacora.Registrar("carrera_firma_no_completada", "solicitud_carrera", s.EntidadId.ToString(), $"referencia={s.ReferenciaExterna}", ct);
    }
}
