namespace Gente360.Dominio.Instituciones;

/// <summary>El codigo (slug de login) de la institucion ya existe.</summary>
public sealed class CodigoInstitucionDuplicadoException(string codigo)
    : Exception($"El codigo de institucion '{codigo}' ya existe.")
{
    public string Codigo { get; } = codigo;
}

public interface IInstitucionRepositorio
{
    /// <exception cref="CodigoInstitucionDuplicadoException">Si el codigo ya existe (indice unico).</exception>
    Task<Institucion> CrearAsync(Institucion institucion, CancellationToken ct = default);
    Task<IReadOnlyList<Institucion>> ListarAsync(CancellationToken ct = default);
    Task<bool> ExisteCodigoAsync(string codigo, CancellationToken ct = default);
}
