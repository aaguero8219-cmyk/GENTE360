namespace Gente360.Dominio.Expediente.AccionesPersonal;

public interface ITipoAprobacionRepositorio
{
    Task<IReadOnlyList<TipoAprobacion>> ListarAsync(long inst, bool soloActivos, CancellationToken ct = default);
    /// <summary>Tipo de aprobacion con sus pasos ordenados; null si no existe.</summary>
    Task<(TipoAprobacion Tipo, IReadOnlyList<PasoAprobacionTipo> Pasos)?> ObtenerAsync(long inst, long id, CancellationToken ct = default);
    Task<long> CrearAsync(TipoAprobacion tipo, long usuarioId, CancellationToken ct = default);
    Task ActualizarAsync(TipoAprobacion tipo, long usuarioId, CancellationToken ct = default);
    /// <summary>Reemplaza la cadena completa de pasos (orden, aprobador) del tipo.</summary>
    Task ReemplazarPasosAsync(long inst, long tipoId, IReadOnlyList<(int Orden, long PersonaId)> pasos, long usuarioId, CancellationToken ct = default);
}
