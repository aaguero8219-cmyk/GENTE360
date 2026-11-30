namespace Gente360.Dominio.Vacaciones;

public interface IFeriadoRepositorio
{
    Task<long> CrearAsync(Feriado f, long usuarioId, CancellationToken ct = default);
    Task<Feriado?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<IReadOnlyList<Feriado>> ListarAsync(long inst, int? anio, CancellationToken ct = default);
    Task ActualizarAsync(Feriado f, long usuarioId, CancellationToken ct = default);
    Task DesactivarAsync(long inst, long id, long usuarioId, CancellationToken ct = default);
    Task<IReadOnlySet<DateOnly>> FechasActivasAsync(long inst, int anioDesde, int anioHasta, CancellationToken ct = default);
}
