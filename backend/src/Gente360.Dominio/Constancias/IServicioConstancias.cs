namespace Gente360.Dominio.Constancias;

/// <summary>Resultado de emitir: la constancia o el motivo del fallo (exactamente uno de los dos).</summary>
public sealed record EmisionConstancia(ConstanciaEmitida? Constancia, MotivoFalloEmision? Fallo);

public interface IServicioConstancias
{
    Task<EmisionConstancia> EmitirAsync(long institucionId, long personaId, TipoConstancia tipo, long actorId, CancellationToken ct = default);
}
