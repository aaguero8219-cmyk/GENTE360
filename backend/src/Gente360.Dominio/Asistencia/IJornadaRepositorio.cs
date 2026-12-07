namespace Gente360.Dominio.Asistencia;

public enum ResultadoJornada { Ok, CodigoDuplicado, DiasInvalidos }

/// <summary>Repositorio de jornadas. Toda consulta filtra por InstitucionId ademas de la RLS.</summary>
public interface IJornadaRepositorio
{
    Task<(ResultadoJornada, Jornada?)> CrearAsync(long inst, Jornada jornada, IReadOnlyList<JornadaDia> dias, CancellationToken ct = default);
    Task<Jornada?> ObtenerAsync(long inst, long jornadaId, CancellationToken ct = default);
    Task<IReadOnlyList<Jornada>> ListarAsync(long inst, CancellationToken ct = default);
    Task<IReadOnlyList<JornadaDia>> DiasAsync(long inst, long jornadaId, CancellationToken ct = default);
}
