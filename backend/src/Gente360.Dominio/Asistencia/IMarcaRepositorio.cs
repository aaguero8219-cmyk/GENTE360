namespace Gente360.Dominio.Asistencia;

/// <summary>Repositorio de marcas (solo agrega y consulta). Toda consulta filtra por InstitucionId ademas de la RLS.</summary>
public interface IMarcaRepositorio
{
    Task<Marca> RegistrarAsync(long inst, Marca marca, CancellationToken ct = default);
    Task<IReadOnlyList<Marca>> DelDiaAsync(long inst, long personaId, DateOnly fecha, CancellationToken ct = default);
}
