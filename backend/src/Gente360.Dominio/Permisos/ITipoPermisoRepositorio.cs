namespace Gente360.Dominio.Permisos;

public interface ITipoPermisoRepositorio
{
    Task<IReadOnlyList<TipoPermiso>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default);
    Task<TipoPermiso?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<long> CrearAsync(TipoPermiso tipo, long usuarioId, CancellationToken ct = default);
    /// <summary>Los tipos no se borran; se desactivan con Activo = false.</summary>
    Task ActualizarAsync(TipoPermiso tipo, long usuarioId, CancellationToken ct = default);
}
