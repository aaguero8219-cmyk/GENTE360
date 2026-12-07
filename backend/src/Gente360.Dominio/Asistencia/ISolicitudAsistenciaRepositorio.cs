namespace Gente360.Dominio.Asistencia;

/// <summary>Repositorio de solicitudes de asistencia. Toda consulta filtra por InstitucionId ademas de la RLS.</summary>
public interface ISolicitudAsistenciaRepositorio
{
    Task<SolicitudAsistencia> CrearAsync(long inst, SolicitudAsistencia solicitud, CancellationToken ct = default);
    Task<SolicitudAsistencia?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task GuardarAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudAsistencia>> DePersonaAsync(long inst, long personaId, CancellationToken ct = default);
    Task<IReadOnlyList<SolicitudAsistencia>> PorEstadoAsync(long inst, EstadoSolicitudAsistencia estado, CancellationToken ct = default);
    /// <summary>Solicitudes en estado Aprobada de la persona en esa fecha (las que la calculadora aplica).</summary>
    Task<IReadOnlyList<SolicitudAsistencia>> AprobadasDelDiaAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default);
}
