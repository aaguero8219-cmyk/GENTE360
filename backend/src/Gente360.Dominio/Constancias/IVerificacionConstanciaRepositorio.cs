namespace Gente360.Dominio.Constancias;

public interface IVerificacionConstanciaRepositorio
{
    /// <summary>Busca por codigo sin contexto de institucion (endpoint publico).</summary>
    Task<VerificacionConstancia?> ObtenerPorCodigoAsync(string codigo, CancellationToken ct = default);
}
