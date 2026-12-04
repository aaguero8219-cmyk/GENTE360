namespace Gente360.Dominio.Constancias;

/// <summary>Se intento crear una segunda solicitud pendiente del mismo (persona, tipo).</summary>
public sealed class ConstanciaOficialDuplicadaException(long personaId, TipoConstancia tipo)
    : Exception($"Ya existe una solicitud pendiente de la persona {personaId} para el tipo {tipo}.")
{
    public long PersonaId { get; } = personaId;
    public TipoConstancia Tipo { get; } = tipo;
}

/// <summary>Fila de la bandeja de RH: la solicitud mas el nombre del funcionario (join con Persona).</summary>
public sealed record ItemBandejaConstanciaOficial(SolicitudConstanciaOficial Solicitud, string Nombre);

public interface ISolicitudConstanciaOficialRepositorio
{
    /// <summary>Crea la solicitud en estado Solicitada (con bitacora). Si ya hay una pendiente del mismo
    /// (persona, tipo) lanza <see cref="ConstanciaOficialDuplicadaException"/>.</summary>
    Task CrearSolicitadaAsync(SolicitudConstanciaOficial s, long actorId, CancellationToken ct = default);

    /// <summary>Bandeja de RH: solicitudes en estado Solicitada (con el nombre del funcionario), las mas antiguas primero.</summary>
    Task<IReadOnlyList<ItemBandejaConstanciaOficial>> BandejaAsync(long inst, CancellationToken ct = default);

    /// <summary>Solicitudes de una persona, las mas recientes primero.</summary>
    Task<IReadOnlyList<SolicitudConstanciaOficial>> MisAsync(long inst, long personaId, CancellationToken ct = default);

    Task<SolicitudConstanciaOficial?> ObtenerAsync(long inst, long id, CancellationToken ct = default);

    /// <summary>Solicitada -> EnFirma. Devuelve false si no existe o no esta Solicitada.</summary>
    Task<bool> MarcarEnFirmaAsync(long inst, long id, long solicitudFirmaId, long emitidaPor, CancellationToken ct = default);

    /// <summary>EnFirma -> Firmada. Devuelve false si no existe o no esta EnFirma.</summary>
    Task<bool> MarcarFirmadaAsync(long inst, long id, long documentoFirmadoId, DateTimeOffset fechaFirma, CancellationToken ct = default);

    /// <summary>Solicitada o EnFirma -> Rechazada. Devuelve false si no existe o ya es terminal.</summary>
    Task<bool> RechazarAsync(long inst, long id, long actorId, string motivo, CancellationToken ct = default);

    /// <summary>
    /// La firma en RUBRICA no se completo (vencida/cancelada): deja rastro en bitacora
    /// (<c>constancia_oficial_firma_no_completada</c>) y, si estaba EnFirma y no hay ya una pendiente del mismo
    /// (persona, tipo), la devuelve a Solicitada para que RH pueda re-emitir. Devuelve false si no existe.
    /// </summary>
    Task<bool> RegistrarFirmaNoCompletadaAsync(long inst, long id, CancellationToken ct = default);
}
