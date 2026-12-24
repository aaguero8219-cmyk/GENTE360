namespace Gente360.Dominio.Asistencia;

public interface ISitioTrabajoRepositorio
{
    Task<IReadOnlyList<SitioTrabajo>> ListarAsync(long inst, CancellationToken ct = default);
    Task<SitioTrabajo?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<SitioTrabajo> CrearAsync(long inst, SitioTrabajo s, CancellationToken ct = default);
    /// <summary>False si el sitio no existe en la institucion.</summary>
    Task<bool> ActualizarAsync(long inst, long id, string nombre, double lat, double lng, int radio, bool activo, CancellationToken ct = default);
}
