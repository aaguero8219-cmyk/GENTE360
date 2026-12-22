namespace Gente360.Dominio.Organigrama;

public interface ITipoUnidadRepositorio
{
    Task<IReadOnlyList<TipoUnidad>> ListarAsync(long inst, CancellationToken ct);
    Task<TipoUnidad?> ObtenerAsync(long inst, long id, CancellationToken ct);
}
