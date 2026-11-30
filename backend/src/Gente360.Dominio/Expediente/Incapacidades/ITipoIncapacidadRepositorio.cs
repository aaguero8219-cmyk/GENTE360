namespace Gente360.Dominio.Expediente.Incapacidades;

public interface ITipoIncapacidadRepositorio
{
    Task<IReadOnlyList<TipoIncapacidad>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default);
    Task<TipoIncapacidad?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<long> CrearAsync(TipoIncapacidad tipo, long usuarioId, CancellationToken ct = default);
    /// <summary>Los tipos no se borran; se desactivan con Activo = false.</summary>
    Task ActualizarAsync(TipoIncapacidad tipo, long usuarioId, CancellationToken ct = default);
}
