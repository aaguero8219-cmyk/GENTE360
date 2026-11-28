namespace Gente360.Dominio.Instituciones;

public interface IInstitucionRepositorio
{
    Task<Institucion> CrearAsync(Institucion institucion, CancellationToken ct = default);
    Task<IReadOnlyList<Institucion>> ListarAsync(CancellationToken ct = default);
}
