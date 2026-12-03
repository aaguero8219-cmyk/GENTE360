namespace Gente360.Dominio.Constancias;

public interface IConstanciaRepositorio
{
    /// <summary>Crea la constancia y su fila de verificacion, asigna el numero y registra bitacora, en una transaccion.</summary>
    Task<ConstanciaEmitida> CrearAsync(ConstanciaEmitida c, VerificacionConstancia v, long actorId, CancellationToken ct = default);

    Task<IReadOnlyList<ConstanciaEmitida>> ListarDePersonaAsync(long institucionId, long personaId, CancellationToken ct = default);

    Task<ConstanciaEmitida?> ObtenerAsync(long institucionId, long id, CancellationToken ct = default);

    /// <summary>Anula la constancia (y marca no vigente su verificacion) en una transaccion.</summary>
    Task AnularAsync(ConstanciaEmitida c, long actorId, string motivo, CancellationToken ct = default);
}
