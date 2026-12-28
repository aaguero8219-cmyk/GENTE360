namespace Gente360.Dominio.Asistencia;

/// <summary>Repositorio de solicitudes de asistencia. Toda consulta filtra por InstitucionId ademas de la RLS.</summary>
public interface ISolicitudAsistenciaRepositorio
{
    /// <summary>Crea la solicitud. Con <paramref name="actorId"/> registra en la misma transaccion la bitacora
    /// <c>asistencia_solicitud_creada</c>, de la que el generador de eventos deriva el aviso a la jefatura.</summary>
    Task<SolicitudAsistencia> CrearAsync(long inst, SolicitudAsistencia solicitud, long? actorId = null, CancellationToken ct = default);
    Task<SolicitudAsistencia?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task GuardarAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudAsistencia>> DePersonaAsync(long inst, long personaId, CancellationToken ct = default);
    /// <summary>Solicitudes de la institucion (todas o de un estado) con la unidad de la persona, para que la bandeja filtre por alcance.</summary>
    Task<IReadOnlyList<(SolicitudAsistencia Solicitud, long? UnidadId, string PersonaNombre)>> BandejaAsync(long inst, EstadoSolicitudAsistencia? estado, CancellationToken ct = default);
    /// <summary>Aprueba o rechaza la solicitud (sella ResueltoPor/FechaResolucion/MotivoResolucion) y registra en la misma
    /// transaccion la bitacora <c>asistencia_solicitud_aprobada|rechazada</c>, de la que se deriva el aviso al solicitante.</summary>
    Task ResolverAsync(long inst, SolicitudAsistencia solicitud, bool aprobar, long actorId, string? motivo, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudAsistencia>> PorEstadoAsync(long inst, EstadoSolicitudAsistencia estado, CancellationToken ct = default);
    /// <summary>Solicitudes en estado Aprobada de la persona en esa fecha (las que la calculadora aplica).</summary>
    Task<IReadOnlyList<SolicitudAsistencia>> AprobadasDelDiaAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default);
}
