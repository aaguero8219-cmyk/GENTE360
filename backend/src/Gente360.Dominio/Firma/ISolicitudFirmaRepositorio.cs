namespace Gente360.Dominio.Firma;

public interface ISolicitudFirmaRepositorio
{
    /// <summary>Crea la solicitud en estado Enviada (con bitacora). Una referencia repetida viola el indice unico (23505).</summary>
    Task CrearEnviadaAsync(SolicitudFirma s, long actorId, CancellationToken ct = default);

    Task<SolicitudFirma?> PorReferenciaAsync(long inst, string referencia, CancellationToken ct = default);

    /// <summary>Numero de solicitudes de firma ya creadas para un tramite (para discriminar el intento de la referencia).</summary>
    Task<int> ContarPorEntidadAsync(long inst, string entidadTipo, long entidadId, CancellationToken ct = default);

    Task<SolicitudFirma?> ObtenerAsync(long inst, long id, CancellationToken ct = default);

    /// <summary>Marca Firmada; devuelve false si la solicitud no existe.</summary>
    Task<bool> MarcarFirmadaAsync(long inst, long id, long documentoId, Guid eventoId, CancellationToken ct = default);

    Task<bool> MarcarNoCompletadaAsync(long inst, long id, Guid eventoId, CancellationToken ct = default);

    Task<bool> MarcarCanceladaAsync(long inst, long id, long actorId, CancellationToken ct = default);
}
