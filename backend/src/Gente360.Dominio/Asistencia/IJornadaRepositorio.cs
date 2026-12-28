namespace Gente360.Dominio.Asistencia;

public enum ResultadoJornada { Ok, CodigoDuplicado, DiasInvalidos, NoEncontrada }

/// <summary>Repositorio de jornadas. Toda consulta filtra por InstitucionId ademas de la RLS.</summary>
public interface IJornadaRepositorio
{
    Task<(ResultadoJornada, Jornada?)> CrearAsync(long inst, Jornada jornada, IReadOnlyList<JornadaDia> dias, CancellationToken ct = default);
    /// <summary>Actualiza datos editables (el codigo es inmutable; proporcion null = se conserva la actual) y reemplaza el horario por dia, en una transaccion.</summary>
    Task<ResultadoJornada> ActualizarAsync(long inst, long jornadaId, string nombre, int toleranciaEntradaMinutos, int toleranciaSalidaMinutos, bool activo, IReadOnlyList<JornadaDia> dias, CancellationToken ct = default, decimal? proporcion = null);
    Task<Jornada?> ObtenerAsync(long inst, long jornadaId, CancellationToken ct = default);
    Task<IReadOnlyList<Jornada>> ListarAsync(long inst, CancellationToken ct = default);
    Task<IReadOnlyList<JornadaDia>> DiasAsync(long inst, long jornadaId, CancellationToken ct = default);
}
