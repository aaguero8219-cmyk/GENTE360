namespace Gente360.Dominio.Organigrama;

public interface ISnapshotCadenaRepositorio
{
    Task GuardarAsync(long inst, long usuarioId, string entidadTipo, long entidadId, CadenaAprobacionResuelta cadena, DateOnly fecha, CancellationToken ct);
    Task<IReadOnlyList<SnapshotCadenaAprobacion>> ListarAsync(long inst, string entidadTipo, long entidadId, CancellationToken ct);
}
