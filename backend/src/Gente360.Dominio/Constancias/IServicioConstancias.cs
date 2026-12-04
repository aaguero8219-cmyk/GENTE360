namespace Gente360.Dominio.Constancias;

/// <summary>Resultado de emitir: la constancia o el motivo del fallo (exactamente uno de los dos).</summary>
public sealed record EmisionConstancia(ConstanciaEmitida? Constancia, MotivoFalloEmision? Fallo);

/// <summary>
/// PDF de una constancia listo para firmar en RUBRICA: sin el QR de GENTE360 y sin persistir una constancia emitida
/// (no hay verificacion publica propia; la autenticidad la da la firma de RUBRICA). <see cref="Pdf"/> y
/// <see cref="Fallo"/> son mutuamente excluyentes. <see cref="PersonaNombre"/> sirve para titular el paquete.
/// </summary>
public sealed record ConstanciaParaFirma(byte[]? Pdf, MotivoFalloEmision? Fallo, string PersonaNombre);

public interface IServicioConstancias
{
    Task<EmisionConstancia> EmitirAsync(long institucionId, long personaId, TipoConstancia tipo, long actorId, CancellationToken ct = default);

    /// <summary>Resuelve y genera el PDF de la constancia SIN el QR de GENTE360, sin persistir nada (constancia oficial, Inc 14).</summary>
    Task<ConstanciaParaFirma> GenerarParaFirmaAsync(long institucionId, long personaId, TipoConstancia tipo, CancellationToken ct = default);
}
