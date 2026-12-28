namespace Gente360.Dominio.Asistencia;

public interface IDiaAsistenciaRepositorio
{
    /// <summary>Inserta el dia o actualiza la fila existente de la misma clave (InstitucionId, PersonaId, Fecha).</summary>
    Task UpsertAsync(long inst, DiaAsistencia d, CancellationToken ct = default);
    Task<DiaAsistencia?> ObtenerAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default);
    /// <summary>Dias de las personas dadas con fecha en [desde, hasta] (ambos extremos incluidos).</summary>
    Task<IReadOnlyList<DiaAsistencia>> DeRangoAsync(long inst, IReadOnlyCollection<long> personaIds, DateOnly desde, DateOnly hasta, CancellationToken ct = default);
}
