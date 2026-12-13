using Gente360.Dominio.Seguridad;

namespace Gente360.Dominio.Vacaciones;

public sealed record ItemBandejaVac(
    long Id, long PersonaId, string PersonaNombre, long? UnidadId,
    DateOnly FechaDesde, DateOnly FechaHasta, decimal DiasHabiles, DateTimeOffset FechaCreacion,
    TipoBoleta Tipo = TipoBoleta.Madre, long? BoletaMadreId = null);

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
    /// <summary>
    /// Alguna de las fechas coincide con un dia de otra boleta vigente (Solicitada/Aprobada) de la persona? Compara a nivel de dia
    /// (los huecos entre tramos no cuentan); una solicitud antigua sin dias se compara por su rango.
    /// </summary>
    Task<bool> SolapaDiasAsync(long inst, long personaId, IReadOnlyCollection<DateOnly> fechas, CancellationToken ct = default);
    /// <summary>Dias de varias solicitudes, por solicitud (un dia partido entre periodos aparece como varias filas).</summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<DiaVacaciones>>> DiasDeVariasAsync(long inst, IReadOnlyCollection<long> solicitudIds, CancellationToken ct = default);
    /// <summary>
    /// Dias habiles de solicitudes madre vigentes (Solicitada/Aprobada) que TODAVIA NO tienen movimiento de consumo vigente
    /// (solicitudes anteriores al libro de periodos). Las boletas con movimientos ya estan descontadas en el saldo por periodos
    /// y NO se cuentan aqui, para no contar dos veces.
    /// </summary>
    Task<decimal> ReservadoAsync(long inst, long personaId, CancellationToken ct = default);
    /// <summary>Solicitudes Solicitada por resolver, mas antiguas primero, de personas en unidades designadas o dentro del alcance central.</summary>
    Task<(IReadOnlyList<ItemBandejaVac> Items, int Total)> BandejaAsync(
        long inst, IReadOnlyCollection<long> unidadesDesignadas, AlcanceVisible? alcanceCentral, int pagina, int tamano, CancellationToken ct = default);
    /// <summary>En una transaccion: solicitud + sus dias + movimientos del libro + bitacora.</summary>
    Task<long> CrearConDiasAsync(SolicitudVacaciones s, IReadOnlyList<DiaVacaciones> dias, IReadOnlyList<MovimientoVacaciones> movimientos, long usuarioId, CancellationToken ct = default);
    Task<IReadOnlyList<DiaVacaciones>> DiasDeAsync(long inst, long solicitudId, CancellationToken ct = default);
    /// <summary>Marca Anulado los movimientos de la solicitud y persiste su estado (ya modificado) con bitacora.</summary>
    Task AnularMovimientosAsync(long inst, long solicitudId, string accion, long usuarioId, CancellationToken ct = default);
    /// <summary>
    /// Fraccion ya reintegrada (o pedida y aun pendiente) de un dia de la madre: suma de los dias de las boletas hijas Solicitada/Aprobada
    /// (las rechazadas o canceladas no cuentan). Permite reintegrar 0.5 ahora y 0.5 despues, nunca mas de lo consumido.
    /// </summary>
    Task<decimal> ReintegradoPorDiaAsync(long inst, long madreId, DateOnly fecha, CancellationToken ct = default);
    /// <summary>
    /// Aprueba una boleta hija (ya modificada, tracked): en una transaccion persiste el estado y escribe los movimientos de Reintegro
    /// (uno por periodo, segun los dias de la hija) y la bitacora. Es el UNICO momento en que una hija mueve el saldo.
    /// </summary>
    Task AprobarReintegroAsync(SolicitudVacaciones hija, string accion, long usuarioId, CancellationToken ct = default);
}
