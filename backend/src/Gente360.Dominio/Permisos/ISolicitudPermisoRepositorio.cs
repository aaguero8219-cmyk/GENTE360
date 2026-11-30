using Gente360.Dominio.Expediente.Antiguedad;
using Gente360.Dominio.Seguridad;

namespace Gente360.Dominio.Permisos;

public sealed record ItemBandejaPermiso(
    long Id, long PersonaId, string PersonaNombre, long? UnidadId,
    long TipoPermisoId, string TipoNombre, UnidadMedidaPermiso Unidad,
    DateOnly FechaInicio, DateOnly? FechaFin, decimal Cantidad, DateTimeOffset FechaCreacion);

public interface ISolicitudPermisoRepositorio
{
    Task<long> CrearAsync(SolicitudPermiso s, long usuarioId, CancellationToken ct = default);
    Task<SolicitudPermiso?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    /// <summary>Solicitudes de la persona, mas recientes primero.</summary>
    Task<IReadOnlyList<SolicitudPermiso>> ListarDePersonaAsync(long inst, long personaId, CancellationToken ct = default);
    /// <summary>Persiste la solicitud (ya modificada) y registra la accion en la bitacora.</summary>
    Task ActualizarAsync(SolicitudPermiso s, string accion, long usuarioId, CancellationToken ct = default);
    /// <summary>
    /// Persiste la solicitud (ya modificada) y la bitacora en UNA transaccion, junto con su efecto en antiguedad:
    /// si <paramref name="periodoACrear"/> no es nulo lo inserta y liga su id en PeriodoNoComputableId; si
    /// <paramref name="eliminarPeriodoLigado"/> elimina el periodo ligado a la solicitud (si lo hay) y limpia el campo.
    /// </summary>
    Task ResolverAsync(SolicitudPermiso s, string accion, long usuarioId, PeriodoNoComputable? periodoACrear,
        bool eliminarPeriodoLigado, CancellationToken ct = default);
    /// <summary>Hay solicitud Solicitada/Aprobada de la persona que traslape el rango (o el dia, con hora si aplica)?</summary>
    Task<bool> SolapaAsync(long inst, long personaId, DateOnly desde, DateOnly hasta,
        TimeOnly? horaInicio, TimeOnly? horaFin, long? excluirId, CancellationToken ct = default);
    /// <summary>Suma de Cantidad de Solicitada + Aprobada del tipo cuyo inicio cae en el anio calendario.</summary>
    Task<decimal> ConsumoAnualAsync(long inst, long personaId, long tipoId, int anio, CancellationToken ct = default);
    /// <summary>Solicitudes Solicitada por resolver, mas antiguas primero, de personas en unidades designadas o dentro del alcance central.</summary>
    Task<(IReadOnlyList<ItemBandejaPermiso> Items, int Total)> BandejaAsync(
        long inst, IReadOnlyCollection<long> unidadesDesignadas, AlcanceVisible? alcanceCentral, int pagina, int tamano, CancellationToken ct = default);
}
