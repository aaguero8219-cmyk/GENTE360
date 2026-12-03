using Gente360.Dominio.Seguridad;

namespace Gente360.Dominio.Expediente.Actualizaciones;

public interface ISolicitudActualizacionRepositorio
{
    Task CrearAsync(SolicitudActualizacionDatos s, long actorId, CancellationToken ct = default);

    Task<IReadOnlyList<SolicitudActualizacionDatos>> ListarDePersonaAsync(long institucionId, long personaId, CancellationToken ct = default);

    Task<SolicitudActualizacionDatos?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default);

    /// <summary>true si la persona ya tiene una solicitud en estado Solicitada.</summary>
    Task<bool> HayPendienteAsync(long institucionId, long personaId, CancellationToken ct = default);

    /// <summary>Bandeja de RH: solicitudes pendientes de personas dentro del alcance, paginada.</summary>
    Task<(IReadOnlyList<SolicitudActualizacionDatos> Items, int Total)> BandejaAsync(
        long institucionId, AlcanceVisible central, int pagina, int tamano, CancellationToken ct = default);

    /// <summary>Persiste la resolucion (accion: aprobar/rechazar/cancelar) + bitacora.</summary>
    Task ResolverAsync(SolicitudActualizacionDatos s, string accion, long actorId, CancellationToken ct = default);
}
