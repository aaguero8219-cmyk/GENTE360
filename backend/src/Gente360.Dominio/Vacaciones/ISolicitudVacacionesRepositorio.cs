using Gente360.Dominio.Seguridad;

namespace Gente360.Dominio.Vacaciones;

public sealed record ItemBandejaVac(
    long Id, long PersonaId, string PersonaNombre, long? UnidadId,
    DateOnly FechaDesde, DateOnly FechaHasta, decimal DiasHabiles, DateTimeOffset FechaCreacion);

public interface ISolicitudVacacionesRepositorio
{
    Task<long> CrearAsync(SolicitudVacaciones s, long usuarioId, CancellationToken ct = default);
    Task<SolicitudVacaciones?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    /// <summary>Solicitudes de la persona, mas recientes primero.</summary>
    Task<IReadOnlyList<SolicitudVacaciones>> ListarPorPersonaAsync(long inst, long personaId, CancellationToken ct = default);
    /// <summary>Persiste el estado de la solicitud (ya modificada) y registra la accion en la bitacora.</summary>
    Task ActualizarEstadoAsync(SolicitudVacaciones s, string accion, long usuarioId, CancellationToken ct = default);
    /// <summary>Hay solicitud Solicitada/Aprobada de la persona que traslape el rango (excluyendo opcionalmente una)?</summary>
    Task<bool> SolapaAsync(long inst, long personaId, DateOnly desde, DateOnly hasta, long? excluyendoId, CancellationToken ct = default);
    /// <summary>Suma de dias habiles de las solicitudes Solicitada + Aprobada.</summary>
    Task<decimal> ReservadoAsync(long inst, long personaId, CancellationToken ct = default);
    /// <summary>Solicitudes Solicitada por resolver, mas antiguas primero, de personas en unidades designadas o dentro del alcance central.</summary>
    Task<(IReadOnlyList<ItemBandejaVac> Items, int Total)> BandejaAsync(
        long inst, IReadOnlyCollection<long> unidadesDesignadas, AlcanceVisible? alcanceCentral, int pagina, int tamano, CancellationToken ct = default);
    /// <summary>En una transaccion: solicitud + sus dias + movimientos del libro + bitacora.</summary>
    Task<long> CrearConDiasAsync(SolicitudVacaciones s, IReadOnlyList<DiaVacaciones> dias, IReadOnlyList<MovimientoVacaciones> movimientos, long usuarioId, CancellationToken ct = default);
    Task<IReadOnlyList<DiaVacaciones>> DiasDeAsync(long inst, long solicitudId, CancellationToken ct = default);
    /// <summary>Marca Anulado los movimientos de la solicitud y persiste su estado (ya modificado) con bitacora.</summary>
    Task AnularMovimientosAsync(long inst, long solicitudId, string accion, long usuarioId, CancellationToken ct = default);
}
