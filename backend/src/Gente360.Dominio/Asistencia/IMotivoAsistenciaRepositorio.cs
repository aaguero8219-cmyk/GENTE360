namespace Gente360.Dominio.Asistencia;

public interface IMotivoAsistenciaRepositorio
{
    Task<IReadOnlyList<MotivoAsistencia>> ListarAsync(long inst, CancellationToken ct = default);
    Task<MotivoAsistencia?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<MotivoAsistencia> CrearAsync(long inst, MotivoAsistencia m, CancellationToken ct = default);
    /// <summary>False si el motivo no existe en la institucion.</summary>
    Task<bool> ActualizarAsync(long inst, long id, string nombre, string aplicaA, bool activo, CancellationToken ct = default);
}
