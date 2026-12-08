namespace Gente360.Dominio.HorasExtra;

public interface ICadenaHorasExtraRepositorio
{
    Task<IReadOnlyList<TipoAprobacionHorasExtra>> ListarAsync(long inst, bool soloActivas, CancellationToken ct = default);
    /// <summary>Cadena con sus pasos ordenados; null si no existe en la institucion.</summary>
    Task<(TipoAprobacionHorasExtra Tipo, IReadOnlyList<PasoAprobacionHorasExtra> Pasos)?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<long> CrearAsync(TipoAprobacionHorasExtra tipo, long usuarioId, CancellationToken ct = default);
    Task ActualizarAsync(TipoAprobacionHorasExtra tipo, long usuarioId, CancellationToken ct = default);
    /// <summary>Reemplaza la cadena completa de pasos (orden, aprobador).</summary>
    Task ReemplazarPasosAsync(long inst, long tipoId, IReadOnlyList<(int Orden, long PersonaId)> pasos, long usuarioId, CancellationToken ct = default);
}
