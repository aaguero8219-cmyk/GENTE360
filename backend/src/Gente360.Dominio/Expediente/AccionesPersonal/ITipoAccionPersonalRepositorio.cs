namespace Gente360.Dominio.Expediente.AccionesPersonal;

public interface ITipoAccionPersonalRepositorio
{
    Task<IReadOnlyList<TipoAccionPersonal>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default);
    Task<TipoAccionPersonal?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<long> CrearAsync(TipoAccionPersonal tipo, long usuarioId, CancellationToken ct = default);
    /// <summary>Los tipos no se borran; se desactivan con Activo = false.</summary>
    Task ActualizarAsync(TipoAccionPersonal tipo, long usuarioId, CancellationToken ct = default);
}
